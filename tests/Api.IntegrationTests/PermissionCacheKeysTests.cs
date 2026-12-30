using System.Text;
using Infrastructure.Permissions;
using StackExchange.Redis;
using Xunit;
using Xunit.Abstractions;

namespace Api.IntegrationTests;

public sealed class PermissionCacheKeysTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("00112233-4455-6677-8899-AABBCCDDEEFF");

    [Fact]
    public void Default_namespace_matches_the_operational_keys_in_script_order()
    {
        var builder = new PermissionCacheKeys("SampleTemplate_", "Api", "Production");
        AssertKeys(builder, "permission", 15661,
        [
            "permissions:v1:{SampleTemplate_|Api|Production}:generation",
            "permissions:v1:{SampleTemplate_|Api|Production}:user:00112233445566778899aabbccddeeff:generation",
            "permissions:v1:{SampleTemplate_|Api|Production}:user:00112233445566778899aabbccddeeff:claims:permission",
            "permissions:v1:{SampleTemplate_|Api|Production}:user:00112233445566778899aabbccddeeff:claims:permission:lease"
        ]);
    }

    [Fact]
    public void Namespace_components_and_claim_type_have_byte_exact_uri_escaping()
    {
        var builder = new PermissionCacheKeys("sample {blue}|%/", "Api+/?#", "آزمایش }");
        AssertKeys(builder, "scope:read /+?&=%{x}|د", 14964,
        [
            "permissions:v1:{sample%20%7Bblue%7D%7C%25%2F|Api%2B%2F%3F%23|%D8%A2%D8%B2%D9%85%D8%A7%DB%8C%D8%B4%20%7D}:generation",
            "permissions:v1:{sample%20%7Bblue%7D%7C%25%2F|Api%2B%2F%3F%23|%D8%A2%D8%B2%D9%85%D8%A7%DB%8C%D8%B4%20%7D}:user:00112233445566778899aabbccddeeff:generation",
            "permissions:v1:{sample%20%7Bblue%7D%7C%25%2F|Api%2B%2F%3F%23|%D8%A2%D8%B2%D9%85%D8%A7%DB%8C%D8%B4%20%7D}:user:00112233445566778899aabbccddeeff:claims:scope%3Aread%20%2F%2B%3F%26%3D%25%7Bx%7D%7C%D8%AF",
            "permissions:v1:{sample%20%7Bblue%7D%7C%25%2F|Api%2B%2F%3F%23|%D8%A2%D8%B2%D9%85%D8%A7%DB%8C%D8%B4%20%7D}:user:00112233445566778899aabbccddeeff:claims:scope%3Aread%20%2F%2B%3F%26%3D%25%7Bx%7D%7C%D8%AF:lease"
        ]);
    }

    [Fact]
    public void Namespace_users_and_claims_are_separated_with_one_slot_per_namespace()
    {
        var production = new PermissionCacheKeys("SampleTemplate_", "Api", "Production");
        var testing = new PermissionCacheKeys("SampleTemplate_", "Api", "Testing");
        var otherInstance = new PermissionCacheKeys("", "Api", "Production");
        var otherApplication = new PermissionCacheKeys("SampleTemplate_", "Worker", "Production");
        var keys = production.ScriptKeys(UserId, "permission");
        var otherUser = production.ScriptKeys(Guid.Empty, "permission");
        var otherClaim = production.ScriptKeys(UserId, "permission:lease");

        Assert.Equal(keys[0], otherUser[0]);
        Assert.Empty(keys[1..].Intersect(otherUser[1..]));
        Assert.Equal(keys[..2], otherClaim[..2]);
        Assert.Empty(keys[2..].Intersect(otherClaim[2..]));
        Assert.All(otherUser.Concat(otherClaim), key => Assert.Equal(15661, HashSlot(key)));

        Assert.Equal("permissions:v1:{SampleTemplate_|Api|Testing}:generation", (string?)testing.SharedGeneration);
        Assert.Empty(keys.Intersect(testing.ScriptKeys(UserId, "permission")));
        Assert.All(testing.ScriptKeys(UserId, "permission"), key => Assert.Equal(15318, HashSlot(key)));

        Assert.Equal("permissions:v1:{|Api|Production}:generation", (string?)otherInstance.SharedGeneration);
        Assert.Empty(keys.Intersect(otherInstance.ScriptKeys(UserId, "permission")));
        Assert.Empty(keys.Intersect(otherApplication.ScriptKeys(UserId, "permission")));
    }

    private static void AssertKeys(PermissionCacheKeys builder, string claimType, int slot, string[] expected)
    {
        var keys = builder.ScriptKeys(UserId, claimType);
        Assert.Equal(expected.Select(key => Encoding.UTF8.GetBytes(key)), keys.Select(key => (byte[]?)key));
        Assert.Equal(keys[0], builder.SharedGeneration);
        Assert.Equal(keys[1], builder.UserGeneration(UserId));
        Assert.All(keys, key => Assert.Equal(slot, HashSlot(key)));
    }

    [Fact]
    public void Synthetic_users_concentrate_in_one_slot_per_namespace_or_spread_across_bucket_tags()
    {
        var users = SyntheticUsers(100_000);
        foreach (var (instance, application, environment) in new[]
        {
            ("SampleTemplate_", "Api", "Production"),
            ("SampleTemplate_", "Api", "Testing"),
            ("SampleTemplate_", "Worker", "Production"),
            ("sample {blue}|%/", "Api+/?#", "آزمایش }")
        })
        {
            var baseline = new PermissionCacheKeys(instance, application, environment);
            var baselineSlot = HashSlot(baseline.SharedGeneration);
            var buckets = Enumerable.Range(0, 16)
                .Select(index => new PermissionCacheKeys(instance, BucketApplication(application, index), environment))
                .ToArray();
            var slots = buckets.Select(keys => HashSlot(keys.SharedGeneration)).ToArray();
            var counts = new int[buckets.Length];
            Assert.Equal(16, slots.Distinct().Count());
            foreach (var user in users)
            {
                var index = Bucket(user, buckets.Length);
                counts[index]++;
                foreach (var key in baseline.ScriptKeys(user, "scope:{read}|آزمایش"))
                    Assert.Equal(baselineSlot, HashSlot(key));
                foreach (var key in buckets[index].ScriptKeys(user, "scope:{read}|آزمایش"))
                    Assert.Equal(slots[index], HashSlot(key));
            }

            Assert.All(counts, count => Assert.InRange(count, 5_500, 7_000));
            output.WriteLine($"{instance}/{application}/{environment}: baseline {baselineSlot}={users.Length}; " +
                $"buckets {string.Join(", ", slots.Zip(counts, (slot, count) => $"{slot}={count}"))}");
        }
    }

    internal static Guid[] SyntheticUsers(int count)
    {
        var random = new Random(1701);
        var bytes = new byte[16];
        var users = new Guid[count];
        for (var index = 0; index < count; index++)
        {
            random.NextBytes(bytes);
            users[index] = new Guid(bytes);
        }

        return users;
    }

    internal static int Bucket(Guid user, int count) => user.ToByteArray()[0] % count;

    internal static string BucketApplication(string application, int index) => FormattableString.Invariant($"{application}.bucket-{index:D2}");

    internal static int HashSlot(RedisKey key)
    {
        ReadOnlySpan<byte> bytes = (byte[]?)key;
        var open = bytes.IndexOf((byte)'{');
        if (open >= 0)
        {
            var afterOpen = bytes[(open + 1)..];
            var close = afterOpen.IndexOf((byte)'}');
            if (close > 0)
                bytes = afterOpen[..close];
        }

        // Redis Cluster uses CRC16/XMODEM modulo 16384.
        ushort crc = 0;
        foreach (var value in bytes)
        {
            crc ^= (ushort)(value << 8);
            for (var bit = 0; bit < 8; bit++)
                crc = (ushort)((crc << 1) ^ ((crc & 0x8000) == 0 ? 0 : 0x1021));
        }

        return crc % 16384;
    }
}
