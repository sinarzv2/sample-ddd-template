-- KEYS in order: shared generation, user generation, permission entry, refill lease.
-- All four keys carry the same Redis Cluster hash tag so the checks and publication are atomic.
-- ARGV in order: full owner token from lookup, JSON payload (empty string releases only),
-- entry TTL in ms, original lease TTL in ms, optional minimum remaining lease TTL in ms.
-- Only the exact owner may delete the lease. Both generations must still match to publish.
-- Returns the stored entry's remaining TTL in ms, or 0 when no entry was published.
if redis.call('GET', KEYS[4]) ~= ARGV[1] then return 0 end
local leaseRemaining = redis.call('PTTL', KEYS[4])
redis.call('DEL', KEYS[4])
if ARGV[2] == '' or leaseRemaining <= tonumber(ARGV[5] or '0') then return 0 end
local shared = redis.call('GET', KEYS[1])
local user = redis.call('GET', KEYS[2])
if not shared or not user or shared .. user ~= string.sub(ARGV[1], 1, 64) then return 0 end
-- Charge the time spent loading against the absolute lifetime.
local remaining = tonumber(ARGV[3]) - tonumber(ARGV[4]) + leaseRemaining
if remaining <= 0 then return 0 end
redis.call('SET', KEYS[3], shared .. user .. ARGV[2], 'PX', remaining)
return remaining
