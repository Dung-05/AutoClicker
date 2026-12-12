# Third-Party Notices

AutoClicker uses the following third-party NuGet packages (configured centrally in `Directory.Packages.props`). License metadata below was verified from each package's `.nuspec` manifest in the NuGet package cache.

## Runtime & Application Dependencies

| Package | Version | License | License URL | Authors / Copyright |
|---|---|---|---|---|
| `Microsoft.Data.Sqlite` | `10.0.0` | `MIT` | https://licenses.nuget.org/MIT | Microsoft — © Microsoft Corporation |
| `Microsoft.Data.Sqlite.Core` *(transitive)* | `10.0.0` | `MIT` | https://licenses.nuget.org/MIT | Microsoft — © Microsoft Corporation |
| `SQLitePCLRaw.bundle_e_sqlite3` | `2.1.14` | `Apache-2.0` | https://licenses.nuget.org/Apache-2.0 | Eric Sink — Copyright 2014-2024 SourceGear, LLC |
| `SQLitePCLRaw.core` *(transitive)* | `2.1.14` | `Apache-2.0` | https://licenses.nuget.org/Apache-2.0 | Eric Sink — Copyright 2014-2024 SourceGear, LLC |
| `SQLitePCLRaw.lib.e_sqlite3` *(transitive)* | `2.1.14` | `Apache-2.0` | https://licenses.nuget.org/Apache-2.0 | Eric Sink — Copyright 2014-2024 SourceGear, LLC |
| `SQLitePCLRaw.provider.e_sqlite3` *(transitive)* | `2.1.14` | `Apache-2.0` | https://licenses.nuget.org/Apache-2.0 | Eric Sink — Copyright 2014-2024 SourceGear, LLC |
| `Microsoft.Extensions.Hosting` | `10.0.0` | `MIT` | https://licenses.nuget.org/MIT | Microsoft — © Microsoft Corporation |
| `Microsoft.Extensions.DependencyInjection` | `10.0.0` | `MIT` | https://licenses.nuget.org/MIT | Microsoft — © Microsoft Corporation |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | `10.0.0` | `MIT` | https://licenses.nuget.org/MIT | Microsoft — © Microsoft Corporation |
| `Microsoft.Extensions.Logging.Abstractions` | `10.0.0` | `MIT` | https://licenses.nuget.org/MIT | Microsoft — © Microsoft Corporation |
| `Microsoft.Extensions.Logging.Debug` | `10.0.0` | `MIT` | https://licenses.nuget.org/MIT | Microsoft — © Microsoft Corporation |

## Test-Only Dependencies (Not Shipped in Application Binaries)

| Package | Version | License | License URL | Authors / Copyright |
|---|---|---|---|---|
| `Microsoft.NET.Test.Sdk` | `17.14.1` | `MIT` | https://licenses.nuget.org/MIT | Microsoft — © Microsoft Corporation |
| `xunit` | `2.9.3` | `Apache-2.0` | https://licenses.nuget.org/Apache-2.0 | jnewkirk, bradwilson — Copyright (C) .NET Foundation |
| `xunit.runner.visualstudio` | `3.1.4` | `Apache-2.0` | https://licenses.nuget.org/Apache-2.0 | jnewkirk, bradwilson — Copyright (C) .NET Foundation |

## Attribution Notes

- **Apache-2.0 packages (`SQLitePCLRaw.*`):** When redistributing binaries containing `SQLitePCLRaw` libraries, include this notice file and preserve upstream copyright/license notices per Apache License 2.0 Section 4.
- **Native SQLite (`e_sqlite3`):** SQLite itself is in the public domain; the `SQLitePCLRaw.lib.e_sqlite3` wrapper/packaging is licensed under `Apache-2.0`.
- **Microsoft .NET / Extensions (`MIT`):** Retain Microsoft copyright and MIT permission notice in redistributions where required.
