# Kirloskar chillers AI-Driven Parametric CAD Automation

## Project Overview

This project is a C#/.NET engineering application that automates the design of a parametric L-bracket. It accepts bracket dimensions entered manually or extracted from natural-language text, validates the design, constructs a rounded 3D solid, and produces CAD documentation.

The implementation provides:

- Manual and Gemini-assisted natural-language parameter input, with a local rule-based NLP fallback.
- Parametric L-bracket model generation.
- DFM validation before geometry generation.
- OpenCascade 3D geometry, STL and B-REP outputs.
- A millimetre DXF technical drawing with views, dimensions and a title block.
- Final volume, steel mass and total mounting-hole calculations.
## Application Preview

### Application Dashboard
![Application Dashboard](docs/images/application-dashboard.png)

### Natural Language Input
Describe the required bracket in plain English. The application extracts the engineering parameters.

![Natural Language Input](docs/images/nlp-input.png)

### Generated 3D Model
![Generated 3D Bracket](docs/images/generated-3d-bracket.png)

### Generated 2D Engineering Drawing
![Generated DXF Drawing](docs/images/generated-2d-drawing.png)

## Technology Stack

| Component | Actual implementation |
|---|---|
| Language | C# |
| Runtime | .NET 8, `net8.0-windows7.0` |
| Desktop application | Windows Forms |
| CAD kernel | OpenCascade through `Occt.NET` 7.9.0 |
| DXF library | `IxMilia.Dxf` 0.8.4 |
| STL export | Native C++17 `StlExporter.exe` using OpenCascade, built with CMake/MSVC |
| Natural-language extraction | Google Gemini API through `HttpClient`, plus local rule-based C# NLP |
| JSON and metadata | `System.Text.Json` |

`geometry3Sharp` 1.0.324 is declared by the project, but no source usage was found in the inspected application code.

## Setup Instructions

### Prerequisites

- Windows 10 or Windows 11, x64.
- .NET 8 SDK with Windows desktop support.
- The `Occt.NET` 7.9.0 package restored by NuGet.
- A native `StlExporter.exe` for STL generation.
- CMake 3.20 or later and an MSVC C++ toolchain only when rebuilding `native/StlExporter`.
- `GEMINI_API_KEY` for Gemini-assisted natural-language extraction. Gemini is optional because the application can use local NLP.

### Restore and Build

Run all commands from `CADAutomation/`:

```powershell
cd C:\Users\Onkar\Desktop\KirloskarCAD\CADAutomation

dotnet restore .\CADAutomation.csproj
dotnet build .\CADAutomation.csproj --no-restore

dotnet restore .\CADAutomation.UI\CADAutomation.UI.csproj
dotnet build .\CADAutomation.UI\CADAutomation.UI.csproj --no-restore
```

The native STL exporter can be built explicitly with:

```powershell
cmake -S .\native\StlExporter -B .\native\StlExporter\build -A x64 `
  -DOCCT_ROOT="C:/path/to/OCCT790"
cmake --build .\native\StlExporter\build --config Release
```

The exporter search accepts `STL_EXPORTER_PATH`, then checks the application directory and the native build directories. `OCCT_ROOT` and `OCCT_BASE_DIR` may also supply native OCCT runtime paths.

## How to Run

### Windows Forms application

```powershell
dotnet run --project .\CADAutomation.UI\CADAutomation.UI.csproj
```

The UI provides dashboard, manual/Natural Language bracket entry, DFM feedback, generated output paths and design history.

### Console application

Generate the default bracket:

```powershell
dotnet run --project .\CADAutomation.csproj
```

Generate from the supplied JSON input:

```powershell
dotnet run --project .\CADAutomation.csproj -- --input .\Inputs\bracket-sample.json
```

Generate from a natural-language description:

```powershell
dotnet run --project .\CADAutomation.csproj -- --natural-language "Create an L bracket with a 200 mm vertical leg, 120 mm horizontal leg, 60 mm width, 5 mm thickness, 4 mm bend radius, 10 mm mounting holes, and 3 holes per leg."
```

Running `--natural-language` without a description opens an interactive prompt.

Run the three assignment cases:

```powershell
dotnet run --project .\CADAutomation.csproj -- --test-cases
```

Optional Gemini configuration:

```powershell
$env:GEMINI_API_KEY = "your-api-key"
$env:GEMINI_MODEL = "gemini-3.5-flash-lite"
```

The implemented default model is `gemini-3.5-flash-lite`.

Run the project parser/output test executable:

```powershell
dotnet run --project .\Tests\CADAutomation.ParserTests.csproj
```

## Geometric Mathematics

The bracket parameters are:

- `L1`: vertical leg length.
- `L2`: horizontal leg length.
- `W`: bracket width/extrusion distance.
- `T`: plate thickness.
- `R`: inner bend radius.
- `D`: mounting-hole diameter.
- `N`: holes per leg.

The generator creates a closed profile in the XY plane, adds 90-degree inner and outer bend arcs, and extrudes it along Z by `W`.

- Inner bend radius: `R`
- Outer bend radius: `R + T`
- Bend-centre coordinate: `R + T`

For mounting holes:

```text
Hole radius = D / 2
First hole centre = R + T + 1.5D
Horizontal last hole centre = L2 - 1.5D
Vertical last hole centre = L1 - 1.5D
```

For each leg, hole centres are evenly spaced with:

```text
holeCentre(i) = firstHoleCentre
                + i * (lastHoleCentre - firstHoleCentre) / (N - 1)
```

When `N = 1`, the first-hole-centre position is used. The implementation cuts `N` holes in the horizontal leg and `N` holes in the vertical leg, for `2N` holes in total. The cutter cylinders have height `T + 2 mm`, extending 1 mm beyond each plate face to create through-holes.

Final volume is obtained from the final OpenCascade solid:

```text
Volume (mm³) = currentShape.Volume
```

The implementation then uses the steel density `7.85 g/cm³`:

```text
Mass (g) = Volume (mm³) * 7.85 / 1000
```

Native STL meshing uses linear deflection `0.2 mm` and angular deflection `0.35 radians`.

## DFM Validation

`DesignValidator` performs five checks before CAD generation:

| Requirement | Implemented limit |
|---|---|
| Minimum thickness | `T >= 2.0 mm` |
| Hole-to-width ratio | `D <= 0.5W` |
| Edge clearance | `1.5D <= W / 2` |
| Bend clearance | `R + T + 1.5D <= min(L1, L2)` |
| Hole spacing | `(N - 1)D <= availableLength`, where `availableLength = min(L1, L2) - (R + T + 1.5D) - 1.5D` |

Multiple violations are collected and supplied to `DesignRuleException`. A failed validation prevents B-REP, STL and DXF generation.

## Outputs and Required Test Cases

Successful generation produces:

- `BracketBody.brep`: OpenCascade boundary-representation solid.
- `BracketBody.stl`: STL triangular mesh for 3D viewing/use.
- `BracketDrawing.dxf`: R2010, millimetre DXF with front/top views, dimensions and title block.

The existing `Outputs/` folder contains the default CAD files and the JSON/NLP/test-case folders. The assignment test cases are:

| Case | Parameters | Existing output |
|---|---|---|
| Compact | L1=100, L2=80, W=40, T=3, R=3, D=8, N=2 | `Outputs/TestCases/Compact/` contains B-REP, STL and DXF files |
| Heavy-Duty | L1=400, L2=250, W=100, T=8, R=10, D=16, N=4 | `Outputs/TestCases/HeavyDuty/` contains B-REP, STL and DXF files |
| Invalid DFM | L1=60, L2=50, W=20, T=1.5, R=2, D=12, N=3 | No CAD files are generated; `Outputs/TestCases/InvalidDFM_Evidence.png` documents the rejected case |

The invalid case must fail DFM validation and display the collected violation messages rather than entering successful CAD generation. It is not a valid generated bracket.
