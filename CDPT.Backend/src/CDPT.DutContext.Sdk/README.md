# CDPT.DutContext.Sdk

Read-only API for OpenTAP test steps. Add the versioned `CDPT.DutContext.Sdk`
NuGet package to a net8 or net48 test library; it restores the matching
`CDPT.DutContext.Contracts` package and OpenTAP.

```csharp
using CDPT.DutContext.Sdk;

var dut = RunDutContext.For(PlanRun);
var serial = dut.SerialNumber;
var batch = dut.Optional<string>("mes.batchNo");
```

`Required<T>` / `RequiredString` throw `DutContextValueException` if a property
is absent or has an incompatible type. `Optional<T>` returns `default` and
`TryGet<T>` reports whether a compatible value was present. `RunDutContext.For`
throws the same exception if the run has no context, malformed JSON or an
unsupported schema version.

The snapshot belongs to the current `TestPlanRun` and is immutable in the SDK.
It is never written into DUT resource configuration, ComponentSettings or the
provider response. Package version follows the CDPT release; schema
compatibility is represented separately by `SchemaVersion`.

The package contains no `OpenTAP.dll`. At run time `run.ps1` deploys the SDK and
Contracts DLLs under `%TAP_PATH%\Packages\CDPT` with the CDPT test library.
