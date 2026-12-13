== Umbraco.Community.Dictionary.ImportExport - shared sources ==

This folder is NOT a project. It has no .csproj.

It is the single home for the package's C# sources and its back-office client (Client\). Three
wrapper projects compile these same files, each against a different Umbraco major, and produce the same
assembly name and PackageId:

  ..\Umbraco.Community.Dictionary.ImportExport.v17   net10.0   Umbraco [17.0.0, 18.0.0)   package 17.x
  ..\Umbraco.Community.Dictionary.ImportExport.v18   net10.0   Umbraco [18.0.0, 19.0.0)   package 18.x
  ..\Umbraco.Community.Dictionary.ImportExport.v19   net11.0   Umbraco [19.0.0, 20.0.0)   package 19.x

The shared compile items, the client assets and the package metadata are declared once in
Dictionary.ImportExport.Shared.props, which each wrapper imports. Add new source files to THIS
folder and every variant picks them up automatically.

There are no #if preprocessor directives. The one per-major difference is the composer that
registers the package's OpenAPI document (Umbraco 18 replaced Swashbuckle): each wrapper has its
own Composers\UmbracoCommunityDictionaryImportExportApiComposer.cs.

== Client ==

Lit + Vite, in Client\. Requires Node 20.17+ (LTS).

  cd Client
  npm ci                 install (the lockfile is committed)
  npm run build          build into ..\wwwroot\App_Plugins\UmbracoCommunityDictionaryImportExport
  npm run watch          rebuild on change
  npm run generate-client  regenerate src\api from a running v17 test site

The build output is git-ignored; build it before running a test site or packing. Each wrapper
mirrors it into its own wwwroot at build time (git-ignored too), because ASP.NET serves a
project's static web assets from that project's wwwroot in development. Chunk file names are
hashed, so restart a running test site after rebuilding the client.

== Build and test ==

  dotnet build ..\Umbraco.Community.Dictionary.ImportExport.slnx
  dotnet test ..\Umbraco.Community.Dictionary.ImportExport.Tests.v17
  dotnet test ..\Umbraco.Community.Dictionary.ImportExport.Tests.v18
  dotnet test ..\Umbraco.Community.Dictionary.ImportExport.Tests.v19

== Full detail ==

See docs\BUILDING.md in the repository root for the project layout, the test sites, the
Playwright tests, the version-aligned packaging model and the release process.
