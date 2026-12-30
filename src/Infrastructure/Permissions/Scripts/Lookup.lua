-- KEYS in order: shared generation, user generation, permission entry, refill lease.
-- All four keys carry the same Redis Cluster hash tag so lookup and lease acquisition are atomic.
-- ARGV in order: fresh 32-character GUID (hex), lease TTL in ms, user generation TTL in ms.
-- Missing generations get a fresh value so eviction or deletion cannot revive an old entry.
-- A 64-character generation pair prefixes both the entry payload and the lease nonce.
-- Returns {'hit', payload, remaining ms}, {'wait'}, or {'load', owner token}.
-- Hits report the remaining absolute TTL without extending it.
local shared = redis.call('GET', KEYS[1])
if not shared then
    shared = ARGV[1]
    redis.call('SET', KEYS[1], shared)
end
local user = redis.call('GET', KEYS[2])
if not user then
    user = ARGV[1]
    redis.call('SET', KEYS[2], user, 'PX', ARGV[3])
end
local version = shared .. user
local entry = redis.call('GET', KEYS[3])
if entry and string.sub(entry, 1, 64) == version then
    local remaining = redis.call('PTTL', KEYS[3])
    if remaining > 0 then return { 'hit', string.sub(entry, 65), remaining } end
end
local lease = redis.call('GET', KEYS[4])
if lease and string.sub(lease, 1, 64) == version then return { 'wait' } end
local owner = version .. ARGV[1]
redis.call('SET', KEYS[4], owner, 'PX', ARGV[2])
return { 'load', owner }
