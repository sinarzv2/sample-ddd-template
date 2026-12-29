# Step 16 · API and logging packages

| Package | Stable version |
| --- | --- |
| Asp.Versioning.Mvc | 10.2.1 |
| Swashbuckle.AspNetCore and Annotations | 11.0.1 |
| Serilog.AspNetCore and Serilog.Settings.Configuration | 11.0.1 |
| Serilog.Sinks.Console | 6.1.2 |
| Serilog.Extensions.Logging (resolved through Serilog.Extensions.Hosting) | 11.0.1 |

Swagger continues to emit OpenAPI 3.0 at `/swagger/v1/swagger.json` and
`/swagger/v2/swagger.json`. The UI opens V2 by default. Both documents use
explicit versioned operation paths. Requests to unversioned `/api` routes
default to V2 when no version is supplied.

The Swagger `Bearer` scheme uses the OAuth password form against
`SiteSettings:LoginUrl`, which defaults to `/api/v1/account/login`. V1 login
accepts URL-encoded credentials and returns the token DTO at the top level, as
required by this flow. V2 login accepts JSON and wraps its token. The
`BearerToken` HTTP scheme allows pasting an existing JWT. Both schemes send
`Authorization: Bearer <token>`. The documents advertise them as alternatives
on change password, revoke and weather operations. Register, login and refresh
are public operations.

## V2 response schemas from 14B

`FluentResult` contains required `isSuccess` (boolean), `successes`
(array of strings) and `errors` (array of strings). Successful results have
`isSuccess: true` and an empty `errors` array. API error responses use
`FluentResult` with `isSuccess: false`, an empty `successes` array and
localized messages in `errors`. HTTP status codes and protocol headers carry
the transport-level outcome.

| V2 operation | HTTP 200 schema |
| --- | --- |
| Account login and refresh | `FluentResult<TokenDto>` |
| Account register, change password and revoke | `FluentResult` |
| Weather forecast | `FluentResult<WeatherForecast[]>` |

`FluentResult<T>` adds a typed `data` property, omitted when null. Token
payloads retain `access_token`, `refresh_token`, `token_type` and
`expires_in`. V1 keeps its top-level login token and weather array, wrapped
refresh token and empty HTTP 204 responses for register, change password and
revoke.

## Elasticsearch handoff for 16A

Console is the default sink. The optional Compose logging profile uses
Elasticsearch 8.19.27. The existing `Serilog.Sinks.Elasticsearch` 9.0.3
configuration writes to daily indices and remains available in step 16.
The community repository is archived and the
latest 10.0.0 release is marked deprecated on NuGet. Elastic maintains
`Elastic.Serilog.Sinks` 9.0.0, which requires Elastic Stack 8.15 or later.
[Community sink](https://github.com/serilog-contrib/serilog-sinks-elasticsearch)
· [Deprecated release](https://www.nuget.org/packages/Serilog.Sinks.Elasticsearch/10.0.0)
· [Replacement requirements](https://www.nuget.org/packages/Elastic.Serilog.Sinks/9.0.0)

For 16A, map the current loopback endpoint and authentication to the replacement
transport. Choose an ECS data stream and namespace, then verify bootstrap
permissions, ingestion with a least-privilege writer, the fields used by
dashboards and queries, and retention. Use a disposable local stream and confirm
that a known event reaches it while Console still works in both profile modes.
The replacement has no durable mode. If delivery on shutdown or through an
outage is required, verify that requirement before switching. Existing
daily indices need to stay queryable during the transition. A rollback to the
legacy sink resumes daily-index writes, so queries may need to cover both data
locations. Keep the existing sink and environment-variable settings available
until the replacement and rollback are verified.
[Elastic sink documentation](https://www.elastic.co/docs/reference/ecs/logging/dotnet/serilog-data-shipper)
