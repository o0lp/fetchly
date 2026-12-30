# Fetchly documentation

Fetchly builds and executes HTTP requests for API tests without choosing an
assertion library, test framework, or dependency-injection container.
Both synchronous and asynchronous execution are supported.
Start with the [README](../README.md) for a feature overview.

## Guides

- [Getting started](getting-started.md): installation, first request, MSTest and Softly.
- [Building requests](requests.md): route resolution, query strings, body precedence, forms, and headers.
- [Clients and ownership](clients.md): default transport, configured clients, lifetime, cancellation, and parallelism.
- [Recipes](recipes.md): authentication, uploads, setup calls, polling, and failure reports.
- [Bug reports](bug-reports.md): failures that can be pasted into a bug tracker, curl commands, and recording.
- [Responses and errors](responses.md): metadata, typed JSON rules, exceptions, disposal, and safe diagnostics.
- [API reference and migration](api-reference.md): public surface map and compatibility decisions.

## Platforms

The package targets .NET Standard 2.0 and 2.1 plus .NET 8, 9, 10, and 11.
Modern .NET assets have no package dependencies; Standard assets depend on
`System.Text.Json`. There are no ServiceStack or test-framework dependencies.
Tests execute all modern targets and both Standard assets on .NET 8. This does
not claim execution inside every compatible .NET Framework, Mono, or Unity host.

## Documentation conventions

Examples use modern C# and placeholder `example.test` URLs; substitute a real test
service. Where shown, `cancellationToken` and `token` are supplied by the calling
application. Snippets focusing on execution omit test lifecycle and DTO declarations
unless needed; the getting-started MSTest example is complete.

Dispose returned responses/results. Preserve and dispose caller-owned HTTP clients
at the appropriate fixture/application lifetime, not after every request.
Never include secrets or private endpoints in logs, examples, or issue reports.
Use documentation from the tag matching your package version when behavior differs.

Public members also carry XML documentation for IntelliSense; the API map links
to their declarations rather than duplicating every member's signature.
