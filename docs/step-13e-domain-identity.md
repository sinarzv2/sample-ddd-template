# Step 13E domain identity and rehydration

- Entities built on `Entity` compare by exact runtime type and nonempty ID. Transient instances compare by reference. Keep an entity's ID stable while it is a key in a hash-based collection. Value objects compare by exact type and ordered components.
- A new `User` has `Guid.Empty` until the existing persistence path assigns the ID. Rehydration requires a persistent ID. `User` continues to use reference equality as a standalone aggregate, which lets the account adapter associate each loaded instance with its original tracked row.
- Registration keeps the inclusive birth-date range of 1920-01-01 through 2020-01-01. Rehydration accepts historical dates outside that input range, uses the calendar date and treats the default date as missing. It preserves stored name spelling and spacing, requires usable names and a known gender, and does not apply registration's username format or contact rules. A protected refresh session needs both a valid digest and an expiry. Expired sessions can be loaded and follow the existing expiry check.
- Invalid records surface through the existing unexpected-error handler. Error messages identify the failed invariant without including account data. The migration history and relational model remain the same.

## Decisions for the owner

- Confirm whether the fixed registration dates should remain or be replaced by an explicit eligibility rule. Confirm how to handle legacy rows with missing birth dates, names or unknown gender codes. Any repair, backfill or interpretation of those values requires an owner decision.
- Confirm whether a user needs an ID before its first save for a specific business workflow. Such a requirement would need an explicit identity assignment contract.
