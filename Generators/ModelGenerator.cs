using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using CADAutomation.Models;
using Occt;

namespace CADAutomation.Generators;

public sealed record GenerationResult(string StlPath, int HoleCount, double VolumeMm3, double MassGrams);

public class ModelGenerator
{
    private const double SteelDensityGramsPerCubicCentimetre = 7.85;

    public GenerationResult Generate(BracketParameters bracket)
    {
        string projectRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
        return Generate(bracket, Path.Combine(projectRoot, "Outputs"));
    }

    public GenerationResult Generate(BracketParameters bracket, string outputDirectory)
    {
        Console.WriteLine("Building closed rounded profile...");
        double l1 = bracket.Leg1LengthMm;
        double l2 = bracket.Leg2LengthMm;
        double t = bracket.ThicknessMm;
        double r = bracket.BendRadiusMm;
        double width = bracket.WidthMm;
        double holeDiameter = bracket.HoleDiameterMm;
        double holeRadius = holeDiameter / 2.0;
        double bendCentreCoordinate = r + t;

        // This profile is an ordered, continuous loop: outside horizontal, end,
        // inside horizontal, inside bend, inside vertical, end, outside vertical,
        // and the outside bend back to the first point.
        using var bendCentre = new gp_Pnt(bendCentreCoordinate, bendCentreCoordinate, 0);
        using var profileNormal = new gp_Dir(0, 0, 1);
        using var bendAxis = new gp_Ax2(bendCentre, profileNormal);
        using var outerCircle = new gp_Circ(bendAxis, r + t);
        using var innerCircle = new gp_Circ(bendAxis, r);

        using var outerBendStart = new gp_Pnt(bendCentreCoordinate, 0, 0);
        using var horizontalOuterEnd = new gp_Pnt(l2, 0, 0);
        using var horizontalInnerEnd = new gp_Pnt(l2, t, 0);
        using var innerBendStart = new gp_Pnt(bendCentreCoordinate, t, 0);
        using var innerBendEnd = new gp_Pnt(t, bendCentreCoordinate, 0);
        using var verticalInnerEnd = new gp_Pnt(t, l1, 0);
        using var verticalOuterEnd = new gp_Pnt(0, l1, 0);
        using var outerBendEnd = new gp_Pnt(0, bendCentreCoordinate, 0);

        using var outerBottom = new BRepBuilderAPI_MakeEdge(outerBendStart, horizontalOuterEnd);
        using var horizontalEnd = new BRepBuilderAPI_MakeEdge(horizontalOuterEnd, horizontalInnerEnd);
        using var innerHorizontal = new BRepBuilderAPI_MakeEdge(horizontalInnerEnd, innerBendStart);
        using var innerBend = new BRepBuilderAPI_MakeEdge(innerCircle, Math.PI, 1.5 * Math.PI);
        using var innerVertical = new BRepBuilderAPI_MakeEdge(innerBendEnd, verticalInnerEnd);
        using var verticalEnd = new BRepBuilderAPI_MakeEdge(verticalInnerEnd, verticalOuterEnd);
        using var outerVertical = new BRepBuilderAPI_MakeEdge(verticalOuterEnd, outerBendEnd);
        using var outerBend = new BRepBuilderAPI_MakeEdge(outerCircle, Math.PI, 1.5 * Math.PI);

        using var wireBuilder = new BRepBuilderAPI_MakeWire();
        wireBuilder.Add(outerBottom.Edge);
        wireBuilder.Add(horizontalEnd.Edge);
        wireBuilder.Add(innerHorizontal.Edge);
        wireBuilder.Add(innerBend.Edge);
        wireBuilder.Add(innerVertical.Edge);
        wireBuilder.Add(verticalEnd.Edge);
        wireBuilder.Add(outerVertical.Edge);
        wireBuilder.Add(outerBend.Edge);

        if (!wireBuilder.IsDone)
            throw new InvalidOperationException("Could not create the closed rounded bracket profile.");

        Console.WriteLine("Creating face and extruding along bracket width...");
        using var faceBuilder = new BRepBuilderAPI_MakeFace(wireBuilder.Wire);
        if (!faceBuilder.IsDone)
            throw new InvalidOperationException("Could not create a planar face from the rounded bracket profile.");

        using var extrusionVector = new gp_Vec(0, 0, width);
        using var prism = new BRepPrimAPI_MakePrism(faceBuilder.Face, extrusionVector);
        if (!prism.IsDone)
            throw new InvalidOperationException("Could not extrude the rounded bracket profile.");

        Console.WriteLine("Cutting through-holes...");
        TopoDS_Shape currentShape = prism.Shape;
        // Keep Boolean builders alive until STL meshing is complete. In this
        // wrapper, a returned TopoDS_Shape can share native lifetime with its
        // originating algorithm object.
        var retainedBooleanOperations = new List<BRepAlgoAPI_Cut>();
        var retainedHoleCylinders = new List<BRepPrimAPI_MakeCylinder>();
        double firstHoleCentre = r + t + 1.5 * holeDiameter;
        double horizontalLastHoleCentre = l2 - 1.5 * holeDiameter;
        double verticalLastHoleCentre = l1 - 1.5 * holeDiameter;
        int holesCreated = 0;

        // Cylinders extend one millimetre beyond each plate face, so every
        // Boolean cut is a through-hole rather than a blind hole.
        for (int i = 0; i < bracket.HolesPerLeg; i++)
        {
            double x = GetHoleCentre(firstHoleCentre, horizontalLastHoleCentre, bracket.HolesPerLeg, i);
            using var holeAxis = new gp_Ax2(new gp_Pnt(x, -1, width / 2.0), new gp_Dir(0, 1, 0));
            var holeCylinder = new BRepPrimAPI_MakeCylinder(holeAxis, holeRadius, t + 2.0);
            var cut = new BRepAlgoAPI_Cut(currentShape, holeCylinder.Shape);
            cut.Build();
            if (!cut.IsDone)
                throw new InvalidOperationException($"Horizontal through-hole {i + 1} could not be cut.");

            currentShape = cut.Shape;
            retainedHoleCylinders.Add(holeCylinder);
            retainedBooleanOperations.Add(cut);
            holesCreated++;
        }

        for (int i = 0; i < bracket.HolesPerLeg; i++)
        {
            double y = GetHoleCentre(firstHoleCentre, verticalLastHoleCentre, bracket.HolesPerLeg, i);
            using var holeAxis = new gp_Ax2(new gp_Pnt(-1, y, width / 2.0), new gp_Dir(1, 0, 0));
            var holeCylinder = new BRepPrimAPI_MakeCylinder(holeAxis, holeRadius, t + 2.0);
            var cut = new BRepAlgoAPI_Cut(currentShape, holeCylinder.Shape);
            cut.Build();
            if (!cut.IsDone)
                throw new InvalidOperationException($"Vertical through-hole {i + 1} could not be cut.");

            currentShape = cut.Shape;
            retainedHoleCylinders.Add(holeCylinder);
            retainedBooleanOperations.Add(cut);
            holesCreated++;
        }

        string projectRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
        Directory.CreateDirectory(outputDirectory);
        string brepPath = Path.Combine(outputDirectory, "BracketBody.brep");
        string stlPath = Path.Combine(outputDirectory, "BracketBody.stl");

        Console.WriteLine($"Final solid volume before meshing: {currentShape.Volume:F2} mm3");
        using var shapeValidator = new BRepCheck_Analyzer(currentShape, true);
        if (!shapeValidator.IsValid())
            throw new InvalidOperationException("The final Boolean-cut solid is invalid and cannot be meshed safely.");

        // Copy the final Boolean result into an independent OCCT shape before
        // exporting. The builders above remain alive, but the copy also removes
        // any wrapper ownership ambiguity from the export boundary.
        using var shapeCopy = new BRepBuilderAPI_Copy(currentShape, true, true);
        if (!shapeCopy.IsDone)
            throw new InvalidOperationException("Could not copy the final solid for BREP export.");

        TopoDS_Shape exportShape = shapeCopy.Shape;
        using var exportShapeValidator = new BRepCheck_Analyzer(exportShape, true);
        if (!exportShapeValidator.IsValid())
            throw new InvalidOperationException("The copied final solid is invalid and cannot be exported safely.");

        // Serialize the validated B-Rep solid and hand meshing + STL export off
        // to the standalone native C++ StlExporter helper to avoid Occt.NET
        // wrapper meshing issues and isolate native runtime DLLs.
        Console.WriteLine($"Exporting validated BREP to: {brepPath}");
        if (!BRepTools.Write(exportShape, brepPath))
            throw new InvalidOperationException("OpenCascade could not export the final bracket BREP.");

        ExportStlWithNativeHelper(projectRoot, brepPath, stlPath, linearDeflectionMm: 0.2, angularDeflectionRad: 0.35);

        double volumeMm3 = currentShape.Volume;
        double massGrams = volumeMm3 * SteelDensityGramsPerCubicCentimetre / 1000.0;
        return new GenerationResult(stlPath, holesCreated, volumeMm3, massGrams);
    }

    private static void ExportStlWithNativeHelper(
        string projectRoot,
        string brepPath,
        string stlPath,
        double linearDeflectionMm,
        double angularDeflectionRad)
    {
        string? configuredExporter = Environment.GetEnvironmentVariable("STL_EXPORTER_PATH");
        string? exporterExe = ResolveNativeExporterExecutable(
            AppContext.BaseDirectory,
            projectRoot,
            configuredExporter);
        if (exporterExe == null)
            throw new FileNotFoundException(
                "Native StlExporter.exe not found. Build native/StlExporter with CMake (Release x64) or set STL_EXPORTER_PATH.");

        var startInfo = new ProcessStartInfo
        {
            FileName = exporterExe,
            WorkingDirectory = Path.GetDirectoryName(exporterExe) ?? projectRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(brepPath);
        startInfo.ArgumentList.Add(stlPath);
        startInfo.ArgumentList.Add(linearDeflectionMm.ToString("G", CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(angularDeflectionRad.ToString("G", CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("--ascii");

        string existingPath = startInfo.Environment.TryGetValue("PATH", out string? currentPath) && currentPath != null
            ? currentPath
            : Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        startInfo.Environment["PATH"] = BuildNativeExporterPath(
            AppContext.BaseDirectory,
            Environment.GetEnvironmentVariable("OCCT_ROOT"),
            Environment.GetEnvironmentVariable("OCCT_BASE_DIR"),
            existingPath);

        Console.WriteLine($"Running native STL exporter: {exporterExe}");
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start native STL exporter: {exporterExe}");

        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (!string.IsNullOrWhiteSpace(stdout))
            Console.WriteLine(stdout.TrimEnd());
        if (!string.IsNullOrWhiteSpace(stderr))
            Console.Error.WriteLine(stderr.TrimEnd());

        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                $"Native STL exporter failed with exit code {process.ExitCode}. {stderr.Trim()}".Trim());

        var stlInfo = new FileInfo(stlPath);
        if (!stlInfo.Exists || stlInfo.Length == 0)
            throw new InvalidOperationException($"Native STL exporter exited with 0 but STL file is missing or empty: {stlPath}");
    }

    private static string? ResolveNativeExporterExecutable(
        string appBaseDirectory,
        string projectRoot,
        string? configuredExporter)
    {
        string[] candidateExes =
        {
            configuredExporter ?? string.Empty,
            Path.Combine(appBaseDirectory, "StlExporter.exe"),
            Path.Combine(projectRoot, "native", "StlExporter", "build", "StlExporter.exe"),
            Path.Combine(projectRoot, "native", "StlExporter", "build", "Release", "StlExporter.exe")
        };

        return candidateExes.FirstOrDefault(
            path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
    }

    private static string BuildNativeExporterPath(
        string appBaseDirectory,
        string? occtRoot,
        string? occtBaseDirectory,
        string existingPath)
    {
        var runtimeDirs = new List<string>();

        if (!string.IsNullOrWhiteSpace(occtRoot))
            runtimeDirs.Add(Path.Combine(occtRoot, "win64", "vc14", "bin"));

        if (!string.IsNullOrWhiteSpace(occtBaseDirectory))
        {
            string thirdPartyRoot = Path.Combine(occtBaseDirectory, "3rdparty-vc14-64");
            runtimeDirs.Add(Path.Combine(thirdPartyRoot, "tbb-2021.13.0-x64", "bin"));
            runtimeDirs.Add(Path.Combine(thirdPartyRoot, "jemalloc-vc14-64", "bin"));
            runtimeDirs.Add(Path.Combine(thirdPartyRoot, "freeimage-3.18.0-x64", "bin"));
            runtimeDirs.Add(Path.Combine(thirdPartyRoot, "freetype-2.13.3-x64", "bin"));
            runtimeDirs.Add(Path.Combine(thirdPartyRoot, "ffmpeg-3.3.4-64", "bin"));
            runtimeDirs.Add(Path.Combine(thirdPartyRoot, "openvr-1.14.15-64", "bin", "win64"));
        }

        runtimeDirs.Add(Path.Combine(appBaseDirectory, "occt", "x64"));
        // Core places OCCT DLLs beside the executable; the UI places them under occt\x64.
        runtimeDirs.Add(appBaseDirectory);
        return string.Join(
            Path.PathSeparator,
            runtimeDirs.Where(Directory.Exists).Append(existingPath));
    }

    private static double GetHoleCentre(double first, double last, int count, int index) =>
        count == 1 ? first : first + index * (last - first) / (count - 1);

}
