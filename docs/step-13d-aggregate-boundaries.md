# Step 13D · Aggregate boundaries

## Identity and ownership

`IAggregateRoot` extends `IEntity`. `AggregateRoot` supplies the common entity and domain-event implementation. `Entity` normally assigns a new `Guid` on construction, exposes an init-only ID, and treats `Guid.Empty` as transient. Persistent instances compare equal when their exact runtime types and IDs match. Transient instances compare equal only to themselves. `User` implements the root contract directly, uses reference equality, and starts with `Guid.Empty` until persistence assigns its ID. Rehydration requires a nonempty ID. `ValueObject` compares exact types and ordered equality components. `Gender` is a shared `Enumeration`, and `UserPasswordChangedEvent` implements `IDomainEvent`. See [Step 13E · Domain identity and rehydration](step-13e-domain-identity.md).

Here an external ID means the identity of another aggregate. `City.ProvinceId` is the explicit cross-aggregate ID. `Relation.Company.Id`, `Item.Product.Id`, and `Feature.Parent.Id` (when a parent exists) are available through the existing navigations. `Relation.Customer` is the back-reference to the owning root. `NationalCode`, `NationalIdentity`, and `SerialNumber` are business identifiers modeled as value objects. Company assignment and order item duplicate checks use `Entity` equality.

## Existing invariants and operations

| Root | Owned entities and value objects | Invariants and supported operations |
| --- | --- | --- |
| `Customer` | Owns `Relation`. Uses `FullName` (with `Gender`, `FirstName`, and `LastName`), `EmailAddress`, and `NationalCode`. | Construction requires all three values. `AssignToCompany` rejects null, adds a relation for a new company, and keeps the original relation when the company compares equal to an existing one. There is no removal operation. |
| `Company` | `CompanyName`, `NationalIdentity`. | Construction requires both values and normalizes address and description, with an empty fallback. The factories cap the name at 10 characters and require a 10-digit national identity. The root has no later business mutation. |
| `Order` | Owns `Item` (`Count`) and `Payment` (`Price`). | `Create` starts empty and unpaid. `AddItem` rejects a null product and requires a non-null count when adding a new item. Adding a product that compares equal to one already in the order returns an error and preserves the order state. Distinct transient products can each be added. `Count.Create` permits 1–10. `BeginPayment` requires a non-null amount and appends a payment on each successful call. `Price.Create` permits 0–10,000,000. Beginning payment leaves `IsPaid` unchanged. The init-only flag has no domain transition. |
| `Product` | `ProductName`, `SerialNumber`. | Construction requires both values. Their factories cap the name at 100 characters and require a 20-digit serial number. The root has no later business mutation. |
| `Feature` | `FeatureName`, `PackageName`. Its optional parent is a separate `Feature` root. | Construction requires both names. Their factories cap each at 100 characters. A null parent is supported for a top-level feature. There is no reparenting or hierarchy validation operation. |
| `Agent` | `FullName`. | Construction requires a non-null full name. The root has no later business mutation. |
| `City` | `Name`. References `Province` through the navigation and `ProvinceId`. | `Create` requires a province and valid name. `Update` validates before renaming. `ProvinceId` is populated by the persistence relationship or can be supplied at initialization. The domain constructor sets the navigation. |
| `Province` | `Name`. `Cities` contains separately declared `City` roots. | `Create` validates the name and accepts an optional ID. `Update` validates before renaming. `AddCity` validates the name and checks uniqueness in the collection using the current culture's lowercase comparison. `RemoveCity` validates the name and requires a match under the same comparison. |
| `DiscountCoupon` | `DiscountPercent`, `ValidDateFrom`, `ValidDateTo`; the date types derive from the shared `Date` value object. | `Create` and `Update` require a percentage in 0–100, two dates on or after the business date, and an end date on or after the start. `Update` checks all rules before replacing any value. The date value objects also support restoring stored dates. |
| `User` | `Username`, `Password`, `EmailAddress`, `PhoneNumber`, `FullName`, `BirthDate`, and `RefreshToken` value objects. | `Create` validates account input and starts active with an empty ID and no refresh session. `Rehydrate` restores persisted state. The root can issue or revoke a refresh session and raise a password-change event. Identity persistence assigns the stored user ID and manages credentials. |

`Role` implements `IEntity` only. It is an independent Identity entity represented in persistence by `IdentityRoleRecord`. Its domain factory validates a shared `Name` and exposes the resulting string. No domain mutation or ownership by `User` is declared.

## Collection and reference review

- `Customer.Relations`, `Order.Items`, `Order.Payments`, and the common `AggregateRoot.DomainEvents` now return live read-only views. The root can change membership and existing views see the result. The public return types and event methods are preserved.
- `Item` exposes read-only `Count` and `Product`. `Payment` exposes read-only `Amount`. `Relation` exposes init-only links. Their public constructors remain available to sample consumers. Creating a standalone child cannot insert it into a root's collection.
- `Item.Product`, `Relation.Company`, and `Feature.Parent` retain the public navigations. Product, company, and feature expose no mutable business state after construction. Their inherited event-management operations remain public. `Relation.Customer` lets a caller reach the owning root and invoke `AssignToCompany`, which still applies the root's checks. For future mutation or persistence of independently managed roots, prefer their stable IDs at the boundary. Replacing the current navigations would require an explicit compatibility decision.
- The adjacent `Province.Cities` and the separate `User.DomainEvents` implementation still expose their backing collections. `City.Update` can rename a city already in a province without applying `Province.AddCity`'s uniqueness check. Owner review is needed before changing those samples or the City/Province boundary.
- The current EF model maps City, Province, DiscountCoupon and Identity records. The seven reviewed types (`Order`, `Item`, `Payment`, `Customer`, `Relation`, `Product`, `Feature`) have no current EF mapping or HTTP endpoint. This step preserves endpoint contracts, public domain member signatures, EF configuration and migration history.

## Business decisions still open

- Decide whether a company assignment can be revoked, whether company national identity is unique across company IDs, and whether persisted relations should enforce uniqueness under concurrent writes if a store is added.
- Define who sets `IsPaid`, when payment attempts can start or repeat, and whether order totals, retries, or post-payment changes constrain existing operations. Clarify whether product details are historical snapshots or should be looked up by ID if orders are persisted.
- Decide whether feature hierarchy requires cycle prevention, package consistency, or reparenting. Clarify if and how city names must stay unique after rename.
- Confirm whether caller-supplied sentinel value objects and transient external IDs should be allowed in these samples. `Payment` construction currently stores the provided amount directly. `Order.BeginPayment` already checks its amount before constructing a payment.
