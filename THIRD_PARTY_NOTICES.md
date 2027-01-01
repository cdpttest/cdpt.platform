# Third-Party Notices

This file records third-party components that CDPT uses or bundles. It does not relicense those components and does not replace their license texts. The license shipped by each upstream project controls that project's software.

## OpenTAP

**OpenTAP is an independent third-party project and dependency.** It is not part of CDPT's original source code and is not developed, maintained, sponsored, or endorsed by the CDPT project.

- Upstream project: <https://github.com/opentap/opentap/tree/main>
- Upstream license: [Mozilla Public License 2.0 (MPL-2.0)](https://github.com/opentap/opentap/blob/main/LICENSE.txt)
- Copyright and other rights in OpenTAP belong to the original OpenTAP authors and contributors; see the upstream project and the upstream license supplied at [LICENSES/OpenTAP-LICENSE.txt](LICENSES/OpenTAP-LICENSE.txt).
- CDPT does **not** modify OpenTAP source code. The build copies the unmodified upstream `OpenTap.dll` and `OpenTap.Package.dll` entry assemblies into the Runner output directories so the Runner can load the locally installed engine. Any redistribution of those binaries remains subject to OpenTAP's own MPL-2.0 terms, including retaining notices and making the Corresponding Source for the exact distributed OpenTAP version available to recipients.

A copy of the latest upstream OpenTAP license text is included at [LICENSES/OpenTAP-LICENSE.txt](LICENSES/OpenTAP-LICENSE.txt).

A full OpenTAP installation may also contain its own dependencies and tooling with separate notices in their package folders. Those components are not relicensed by CDPT; follow the notices shipped with the OpenTAP installation you redistribute.

## Other third-party components in CDPT build outputs

The following names identify third-party software observed in the CDPT v0.0.1-alpha.1 build outputs. They remain under their respective upstream licenses. The license files and package metadata supplied with each upstream component are authoritative.

### .NET Runner assemblies

- **net8:** NLog, NLog.Extensions.Logging, Microsoft.Extensions.Configuration.*, Microsoft.Extensions.DependencyInjection.*, Microsoft.Extensions.Diagnostics.*, Microsoft.Extensions.Hosting.*, Microsoft.Extensions.Logging.*, Microsoft.Extensions.Options, System.Diagnostics.EventLog.
- **net48:** Microsoft.Bcl.AsyncInterfaces, System.Buffers, System.Memory, System.Numerics.Vectors, System.Runtime.CompilerServices.Unsafe, System.Text.Encodings.Web, System.Text.Json, System.Threading.Tasks.Extensions, System.ValueTuple.

The concrete assemblies and versions in a build are recorded in its `.deps.json` and accompanying package metadata.

### Frontend packages

Production dependencies declared by CDPT.Frontend are `@mdi/font`, `@microsoft/signalr`, `pinia`, `pino`, `vue`, `vue-i18n`, `vue-router`, and `vuetify`. Their production bundles may include transitive third-party modules. Build/test tooling such as Vite, TypeScript, and test runners is used for development and is not a runtime copyright claim by CDPT.

## License of CDPT itself

CDPT original source code is licensed under MPL-2.0; see [LICENSE](LICENSE). That license does not supersede or replace any third-party license listed above.
