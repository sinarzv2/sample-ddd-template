# Step 16 · API and logging packages

| Package | Stable version |
| --- | --- |
| Asp.Versioning.Mvc | 10.2.1 |
| Asp.Versioning.Mvc.ApiExplorer (step 16E) | 10.2.1 |
| Swashbuckle.AspNetCore and Annotations | 11.0.1 |
| Serilog.AspNetCore and Serilog.Settings.Configuration | 11.0.1 |
| Serilog.Sinks.Console | 6.1.2 |
| Serilog.Extensions.Logging (resolved through Serilog.Extensions.Hosting) | 11.0.1 |
| Elastic.Serilog.Sinks (step 16A) | 9.0.0 |

Swagger continues to emit OpenAPI 3.0 at `/swagger/v1/swagger.json` and
`/swagger/v2/swagger.json`. The UI opens V2 by default. Both documents use
explicit versioned operation paths. Requests to `/api` routes without a
version segment must supply `api-version` in the query string.

The Swagger `Bearer` scheme uses the OAuth password form against
`SiteSettings:LoginUrl`, which defaults to `/api/v1/account/login`. V1 login
accepts URL-encoded credentials and returns the token DTO at the top level, as
required by this flow. V2 login accepts JSON and wraps its token. The
`BearerToken` HTTP scheme allows pasting an existing JWT. Both schemes send
`Authorization: Bearer <token>`. The documents advertise them as alternatives
on change password, revoke and weather operations. Register, login and refresh
are public operations.

## Versioning compatibility in 16E

The API reads versions from both the URL segment and the `api-version` query
parameter. Conflicting values return HTTP 400 with the localized ambiguity
error. Swagger uses versioned API Explorer groups and lists only the six
canonical operations for each version.

Requests that omit both version sources return HTTP 400 with the localized
version-required error. A malformed URL version segment returns HTTP 404
with the localized route-not-found error. `POST /api/v2/account/login` and
`POST /api/account/login?api-version=2` both select the V2 JSON login contract.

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

## Elasticsearch migration in 16A

The optional logging profile uses Elasticsearch 9.6.0 with Elastic's
`Elastic.Serilog.Sinks` 9.0.0. Console remains the default. Step 16 used
`Serilog.Sinks.Elasticsearch` 9.0.3 and wrote Serilog-shaped documents to daily
indices. The new sink writes ECS documents to `logs-sample.ddd-<namespace>`.
The default namespace is `local`. Clear the old `Serilog__Using__1` and
`Serilog__WriteTo__1__*` variables from the deployment as part of switching
configuration. [Elastic sink package](https://www.nuget.org/packages/Elastic.Serilog.Sinks/9.0.0) ·
[Elastic's migration guide](https://www.elastic.co/docs/reference/ecs/logging/dotnet/migrating-from-serilog-sinks-elasticsearch)

### Provision a writer

1. Use a setup identity to install the ECS templates. On disposable Compose,
   start the API once with `Logging__Elasticsearch__Bootstrap=true` and the
   local Basic credentials, then stop it. Confirm the selected template with
   `POST /_index_template/_simulate_index/logs-sample.ddd-local`. If needed,
   create the stream with `PUT /_data_stream/logs-sample.ddd-local`. Replace
   `local` consistently for other environments.
2. With the setup identity, create a writer with `POST /_security/api_key`.
   Leave cluster privileges empty and scope indexing to one stream. The
   `auto_configure` privilege permits automatic mapping updates for new ECS
   fields. The writer has no search or template-management access.

   ```json
   {
     "name": "sample-ddd-local-writer",
     "role_descriptors": {
       "writer": {
         "cluster": [],
         "indices": [
           {
             "names": ["logs-sample.ddd-local"],
             "privileges": ["create_doc", "auto_configure"]
           }
         ]
       }
     }
   }
   ```

3. Use the response's `encoded` value as `Logging__Elasticsearch__ApiKey`.
   Clear the setup username and password from the API environment and set
   `Logging__Elasticsearch__Bootstrap=false`. Use HTTPS for remote nodes.
   Compose's authenticated HTTP endpoint is published on loopback.
4. With a separate reader, search the stream for a known event. Use
   `@timestamp`, `message`, `log.level` and `log.logger` for timestamp,
   rendered message, severity and category. Verify the stream's lifecycle
   with `GET /_data_stream/logs-sample.ddd-local` and its applicable ILM or
   data stream lifecycle policy. Set retention explicitly for the deployment.
   This sink version buffers events in memory. An outage, buffer overflow or
   abrupt process exit can lose events.

[API key creation](https://www.elastic.co/docs/api/elasticsearch/operation/operation-security-create-api-key) ·
[Data stream lifecycle](https://www.elastic.co/docs/manage-data/lifecycle/data-stream) ·
[ECS logging configuration](https://www.elastic.co/docs/reference/ecs/logging/dotnet/serilog-data-shipper)

### Historical logs and rollback

Compose mounts a separate `elasticsearch9` directory. Take a snapshot before
moving historical indices and keep the Elasticsearch 8.19.27 data directory
available. Use separate endpoints or ports to query the old
`sample-ddd-local-*` indices and the new ECS stream during the transition.
Check Elastic's upgrade and snapshot compatibility guidance before restoring
or reindexing historical data. Existing dashboards may need to query both
locations and map their different field names.

To roll back, stop the 9.x writer and use the step 16 application build, its
original sink variables, and its 8.19.27 data directory together. Preserve
the 9.x stream and its data directory for events collected after the cutover.
[Elastic upgrade guidance](https://www.elastic.co/docs/deploy-manage/upgrade/deployment-or-cluster) ·
[Snapshot compatibility](https://www.elastic.co/docs/deploy-manage/tools/snapshot-and-restore#snapshot-compatibility)
