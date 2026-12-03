# Launch Folders images from a test AppHost

Use `AddHexalithFoldersContainers` to start Folders Server, Workers and UI without a Folders checkout. `AddHexalithFolders` remains the project-based entry point. The package contains orchestration only. The container entry point accepts full OCI references ending in `@sha256:<digest>` and keeps the Dapr app IDs `folders`, `folders-workers` and `folders-ui`.

The [source-free AppHost](../evidence/mcpcli-folders-handoff/container-smoke/Program.cs) has only `Hexalith.Folders.Aspire` as a Hexalith package dependency. The [smoke README](../evidence/mcpcli-folders-handoff/container-smoke/README.md) lists the job prerequisites and how to run it. The call in an AppHost with the Gateway, Tenants and shared components already composed is:

```csharp
var folders = builder.AddHexalithFoldersContainers(state, pubSub, gateway, tenants,
    new(serverImage, workersImage, uiImage, serverAppToken, workersAppToken, receiptKey)
    {
        ServerSidecar = serverDapr,
        WorkersSidecar = workersDapr,
        UiSidecar = uiDapr,
        DevelopmentWorkloadIssuer = "mcpcli-live-tests",
        DevelopmentWorkloadSigningKey = signingKey,
    });
```

The shared `statestore` must use `keyPrefix: none` so the Server and Workers app IDs can see the same projection keys. Use the same `pubsub`, Redis backend and private control plane as the test Gateway and Tenants. The caller owns component scopes, Dapr access policy and Gateway route registration. Share the receipt signing key with the Gateway and enroll `Hexalith.Folders.Queries.ListFolderAclEntries` for signed forwarding. Keep the synthetic symmetric signing key in the isolated Development fixture. It is not a production authority configuration.

## Release evidence

The published 2.5.0 helper does not expose the container API. The candidate package passed the focused model tests and a Release build in a fresh AppHost with no Folders source or runtime package. The [pinned image list](../evidence/mcpcli-folders-handoff/container-smoke/images.txt) selects the published 2.5.0 Folders images, built from `20bb1e3b31283c36ab4f18c342075fec2df5b231`, and the separately pinned Gateway and Tenants images.

The local candidate launch started the pinned Gateway and Tenants containers against disposable Redis and Dapr processes. Both stayed unhealthy. The Gateway reported `RouteCatalogUnavailableException`, and Tenants reported that no activated catalog matched its host. The Folders receiver correctly remained waiting for those dependencies. A Tenants-to-Dapr metadata request over the local Aspire tunnel also timed out. The local run does not qualify hosted networking or receiver readiness.

Before rerunning, the EventStore and McpCli owners need to supply a supported signed catalog bootstrap for the selected container cohort. Static route registrations are insufficient and the existing McpCli native catalog bootstrap binds project resources. The hosted job also needs registry pull access and a Docker runtime co-located with its private Dapr control plane. Record the published helper version, NuGet repository SHA and hosted run when the centrally scheduled release and the hosted smoke both pass. Receiver readiness and a signed callback check are not approval or execution of the C06/C08/Q29 ACL scenario.
