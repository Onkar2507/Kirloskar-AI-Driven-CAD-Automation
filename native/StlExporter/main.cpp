#include <algorithm>
#include <cmath>
#include <cstdlib>
#include <exception>
#include <filesystem>
#include <iomanip>
#include <iostream>
#include <limits>
#include <string>

#include <BRepCheck_Analyzer.hxx>
#include <BRepMesh_IncrementalMesh.hxx>
#include <BRepTools.hxx>
#include <BRep_Builder.hxx>
#include <BRep_Tool.hxx>
#include <IMeshData_Status.hxx>
#include <IMeshTools_Parameters.hxx>
#include <Poly_Triangulation.hxx>
#include <Standard_Failure.hxx>
#include <Standard_Version.hxx>
#include <StlAPI_Writer.hxx>
#include <TopAbs_ShapeEnum.hxx>
#include <TopExp_Explorer.hxx>
#include <TopLoc_Location.hxx>
#include <TopoDS.hxx>
#include <TopoDS_Face.hxx>
#include <TopoDS_Shape.hxx>
#include <gp_Pnt.hxx>
#include <gp_Trsf.hxx>

namespace
{
void PrintUsage(const char* exeName)
{
    std::cerr
        << "Usage: " << exeName
        << " <input.brep> <output.stl> [linearDeflection=0.2] [angularDeflection=0.35] [--ascii|--binary]\n";
}

bool ParsePositiveDouble(const char* text, double& outValue)
{
    char* end = nullptr;
    const double value = std::strtod(text, &end);
    if (end == text || *end != '\0' || !std::isfinite(value) || value <= 0.0)
    {
        return false;
    }
    outValue = value;
    return true;
}

void PrintMeshStatusFlags(const Standard_Integer flags)
{
    std::cout << "Mesh status flags: 0x" << std::hex << flags << std::dec;
    if (flags == IMeshData_NoError)
    {
        std::cout << " (NoError)\n";
        return;
    }

    std::cout << " (";
    bool first = true;
    auto printFlag = [&](const Standard_Integer bit, const char* name)
    {
        if ((flags & bit) != 0)
        {
            if (!first)
            {
                std::cout << ", ";
            }
            std::cout << name;
            first = false;
        }
    };

    printFlag(IMeshData_OpenWire, "OpenWire");
    printFlag(IMeshData_SelfIntersectingWire, "SelfIntersectingWire");
    printFlag(IMeshData_Failure, "Failure");
    printFlag(IMeshData_ReMesh, "ReMesh");
    printFlag(IMeshData_UnorientedWire, "UnorientedWire");
    printFlag(IMeshData_TooFewPoints, "TooFewPoints");
    printFlag(IMeshData_Outdated, "Outdated");
    printFlag(IMeshData_Reused, "Reused");
    printFlag(IMeshData_UserBreak, "UserBreak");
    std::cout << ")\n";
}

} // namespace

int main(int argc, char* argv[])
{
    try
    {
        if (argc < 3)
        {
            PrintUsage(argc > 0 ? argv[0] : "StlExporter");
            return 1;
        }

        const std::string inputPath = argv[1];
        const std::string outputPath = argv[2];
        double linearDeflection = 0.2;
        double angularDeflection = 0.35;
        bool asciiMode = true;
        int positionalIndex = 0;

        for (int i = 3; i < argc; ++i)
        {
            const std::string arg = argv[i];
            if (arg == "--ascii")
            {
                asciiMode = true;
            }
            else if (arg == "--binary")
            {
                asciiMode = false;
            }
            else if (positionalIndex == 0)
            {
                if (!ParsePositiveDouble(arg.c_str(), linearDeflection))
                {
                    std::cerr << "Invalid linear deflection: " << arg << "\n";
                    return 1;
                }
                ++positionalIndex;
            }
            else if (positionalIndex == 1)
            {
                if (!ParsePositiveDouble(arg.c_str(), angularDeflection))
                {
                    std::cerr << "Invalid angular deflection: " << arg << "\n";
                    return 1;
                }
                ++positionalIndex;
            }
            else
            {
                std::cerr << "Unexpected argument: " << arg << "\n";
                PrintUsage(argv[0]);
                return 1;
            }
        }

        std::cout << "OCCT version: " << OCC_VERSION_COMPLETE << "\n";
        std::cout << "Input BREP: " << inputPath << "\n";
        std::cout << "Output STL: " << outputPath << "\n";
        std::cout << "Meshing parameters: linear=" << linearDeflection
                  << " mm, angular=" << angularDeflection
                  << " rad, relative=false, parallel=false, mode="
                  << (asciiMode ? "ASCII" : "binary") << "\n";

        // 1. Read BREP
        if (!std::filesystem::exists(inputPath))
        {
            std::cerr << "Error: Input BREP file does not exist: " << inputPath << "\n";
            return 2;
        }

        TopoDS_Shape shape;
        BRep_Builder builder;
        if (!BRepTools::Read(shape, inputPath.c_str(), builder) || shape.IsNull())
        {
            std::cerr << "Error: BRepTools::Read failed or returned a null shape.\n";
            return 2;
        }

        // 2. Validate shape
        BRepCheck_Analyzer analyzer(shape, Standard_True);
        if (!analyzer.IsValid())
        {
            std::cerr << "Error: Input BREP shape failed BRepCheck_Analyzer validation.\n";
            return 3;
        }
        std::cout << "BREP validation: valid\n";

        // 3. Clear any pre-existing triangulation and mesh sequentially
        BRepTools::Clean(shape, Standard_True);

        IMeshTools_Parameters params;
        params.Deflection = linearDeflection;
        params.Angle = angularDeflection;
        params.Relative = Standard_False;
        params.InParallel = Standard_False;
        params.CleanModel = Standard_True;
        params.ControlSurfaceDeflection = Standard_True;

        BRepMesh_IncrementalMesh mesher(shape, params);
        const Standard_Integer statusFlags = mesher.GetStatusFlags();
        PrintMeshStatusFlags(statusFlags);

        if (!mesher.IsDone() || (statusFlags & IMeshData_Failure) != 0)
        {
            std::cerr << "Error: BRepMesh_IncrementalMesh did not complete cleanly.\n";
            return 4;
        }

        // 4. Verify triangulation across all faces and compute bounding box
        int totalFaces = 0;
        int meshedFaces = 0;
        int totalTriangles = 0;
        int totalNodes = 0;

        double minX = std::numeric_limits<double>::infinity();
        double minY = std::numeric_limits<double>::infinity();
        double minZ = std::numeric_limits<double>::infinity();
        double maxX = -std::numeric_limits<double>::infinity();
        double maxY = -std::numeric_limits<double>::infinity();
        double maxZ = -std::numeric_limits<double>::infinity();

        for (TopExp_Explorer explorer(shape, TopAbs_FACE); explorer.More(); explorer.Next())
        {
            ++totalFaces;
            const TopoDS_Face& face = TopoDS::Face(explorer.Current());
            TopLoc_Location location;
            const Handle(Poly_Triangulation) triangulation =
                BRep_Tool::Triangulation(face, location);

            if (triangulation.IsNull() || triangulation->NbTriangles() <= 0)
            {
                std::cerr << "Warning: Face " << totalFaces << " has no triangulation.\n";
                continue;
            }

            ++meshedFaces;
            totalTriangles += triangulation->NbTriangles();
            totalNodes += triangulation->NbNodes();

            const gp_Trsf trsf = location.Transformation();
            for (Standard_Integer nodeIdx = 1; nodeIdx <= triangulation->NbNodes(); ++nodeIdx)
            {
                const gp_Pnt pnt = triangulation->Node(nodeIdx).Transformed(trsf);
                minX = std::min(minX, pnt.X());
                minY = std::min(minY, pnt.Y());
                minZ = std::min(minZ, pnt.Z());
                maxX = std::max(maxX, pnt.X());
                maxY = std::max(maxY, pnt.Y());
                maxZ = std::max(maxZ, pnt.Z());
            }
        }

        std::cout << "Faces: " << meshedFaces << "/" << totalFaces << " meshed\n";
        std::cout << "Triangles: " << totalTriangles << ", Nodes: " << totalNodes << "\n";

        if (totalFaces == 0 || meshedFaces == 0 || totalTriangles == 0)
        {
            std::cerr << "Error: Triangulation verification failed (no triangles generated).\n";
            return 5;
        }

        if (meshedFaces < totalFaces)
        {
            std::cerr << "Error: Only " << meshedFaces << " of " << totalFaces
                      << " faces were triangulated.\n";
            return 5;
        }

        std::cout << std::fixed << std::setprecision(4)
                  << "Bounding box: X[" << minX << ", " << maxX << "]"
                  << " Y[" << minY << ", " << maxY << "]"
                  << " Z[" << minZ << ", " << maxZ << "]\n";

        // 5. Ensure output directory exists and write STL
        const std::filesystem::path outPath(outputPath);
        if (outPath.has_parent_path())
        {
            std::filesystem::create_directories(outPath.parent_path());
        }

        StlAPI_Writer writer;
        writer.ASCIIMode() = asciiMode ? Standard_True : Standard_False;
        if (!writer.Write(shape, outputPath.c_str()))
        {
            std::cerr << "Error: StlAPI_Writer::Write failed.\n";
            return 6;
        }

        if (!std::filesystem::exists(outPath) || std::filesystem::file_size(outPath) == 0)
        {
            std::cerr << "Error: STL output file was not created or is empty.\n";
            return 6;
        }

        std::cout << "STL exported successfully ("
                  << std::filesystem::file_size(outPath) << " bytes).\n";
        return 0;
    }
    catch (const Standard_Failure& ex)
    {
        std::cerr << "OCCT exception: "
                  << (ex.GetMessageString() != nullptr ? ex.GetMessageString() : "(no message)")
                  << "\n";
        return 7;
    }
    catch (const std::exception& ex)
    {
        std::cerr << "Standard exception: " << ex.what() << "\n";
        return 7;
    }
    catch (...)
    {
        std::cerr << "Unknown fatal exception occurred.\n";
        return 7;
    }
}
