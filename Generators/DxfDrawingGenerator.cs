using System;
using System.Globalization;
using System.IO;
using CADAutomation.Models;
using IxMilia.Dxf;
using IxMilia.Dxf.Entities;

namespace CADAutomation.Generators;

public class DxfDrawingGenerator
{
    public const string VisibleEdgesLayer = "VISIBLE_EDGES";
    public const string HiddenEdgesLayer = "HIDDEN_EDGES";
    public const string CenterlinesLayer = "CENTERLINES";
    public const string DimensionsLayer = "DIMENSIONS";
    public const string TitleBlockLayer = "TITLE_BLOCK";

    private const string ContinuousLineType = "CONTINUOUS";
    private const string DashedLineType = "DASHED";
    private const string CenterLineType = "CENTER";

    private const double TextHeight = 3.2;
    private const double SmallTextHeight = 2.6;
    private const double ViewLabelHeight = 3.6;
    private const double ArrowLength = 2.8;
    private const double ArrowHalfWidth = 0.85;
    private const double ExtensionGap = 1.5;
    private const double ExtensionOvershoot = 2.0;

    public string Generate(BracketParameters bracket, double massGrams, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(bracket);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        double l1 = bracket.Leg1LengthMm;
        double l2 = bracket.Leg2LengthMm;
        double w = bracket.WidthMm;
        double t = bracket.ThicknessMm;
        double r = bracket.BendRadiusMm;
        double outerR = r + t;
        double holeD = bracket.HoleDiameterMm;
        double holeR = holeD / 2.0;
        int holesPerLeg = bracket.HolesPerLeg;

        double firstHoleCentre = r + t + 1.5 * holeD;
        double horizontalLastHoleCentre = l2 - 1.5 * holeD;
        double verticalLastHoleCentre = l1 - 1.5 * holeD;

        double[] horizontalHoleXs = ComputeHoleCentres(firstHoleCentre, horizontalLastHoleCentre, holesPerLeg);
        double[] verticalHoleYs = ComputeHoleCentres(firstHoleCentre, verticalLastHoleCentre, holesPerLeg);

        double horizontalPitch = holesPerLeg > 1 ? horizontalHoleXs[1] - horizontalHoleXs[0] : 0.0;
        double verticalPitch = holesPerLeg > 1 ? verticalHoleYs[1] - verticalHoleYs[0] : 0.0;

        // Parametric sheet layout in millimetres.
        double leftMargin = 54.0;
        double bottomMargin = 42.0;
        double topMargin = 28.0;
        double viewGap = 46.0;
        double rightOfViewsMargin = 48.0;

        double topX = leftMargin;
        double topY = bottomMargin;

        double frontX = topX;
        double frontY = topY + w + viewGap;

        double titleBlockWidth = 136.0;
        double titleBlockRowHeight = 7.5;
        int titleBlockRows = 13;
        double titleBlockHeight = titleBlockRows * titleBlockRowHeight + 10.0;
        double titleBlockX = frontX + l2 + rightOfViewsMargin;
        double titleBlockY = 12.0;

        double sheetWidth = titleBlockX + titleBlockWidth + 12.0;
        double sheetHeight = Math.Max(frontY + l1 + topMargin, titleBlockY + titleBlockHeight + 16.0);

        var dxf = new DxfFile();
        dxf.Header.Version = DxfAcadVersion.R2010;
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;

        ConfigureLineTypes(dxf);
        ConfigureLayers(dxf);

        // 1. Front view (XY plane, matching ModelGenerator.cs including 90-degree inner bend).
        DrawFrontView(
            dxf, frontX, frontY, l1, l2, t, r, outerR, holeD,
            horizontalHoleXs, verticalHoleYs, firstHoleCentre, verticalLastHoleCentre, verticalPitch);

        // 2. Top view (XZ plane, aligned directly beneath Front view in X).
        DrawTopView(
            dxf, topX, topY, l2, w, t, r, outerR, holeD, holeR,
            horizontalHoleXs, firstHoleCentre, horizontalLastHoleCentre, horizontalPitch);

        // 3. Drawing border and title block.
        DrawBorderAndTitleBlock(
            dxf, sheetWidth, sheetHeight,
            titleBlockX, titleBlockY, titleBlockWidth, titleBlockRowHeight,
            bracket, outerR, horizontalHoleXs, verticalHoleYs,
            horizontalPitch, verticalPitch, massGrams);

        string? directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        dxf.Save(outputPath);
        return outputPath;
    }

    private static double[] ComputeHoleCentres(double first, double last, int count)
    {
        var centres = new double[count];
        for (int i = 0; i < count; i++)
        {
            centres[i] = count == 1 ? first : first + i * (last - first) / (count - 1);
        }
        return centres;
    }

    private static void ConfigureLineTypes(DxfFile dxf)
    {
        bool hasContinuous = false;
        bool hasDashed = false;
        bool hasCenter = false;

        foreach (DxfLineType lt in dxf.LineTypes)
        {
            if (string.Equals(lt.Name, ContinuousLineType, StringComparison.OrdinalIgnoreCase))
                hasContinuous = true;
            else if (string.Equals(lt.Name, DashedLineType, StringComparison.OrdinalIgnoreCase))
                hasDashed = true;
            else if (string.Equals(lt.Name, CenterLineType, StringComparison.OrdinalIgnoreCase))
                hasCenter = true;
        }

        if (!hasContinuous)
        {
            dxf.LineTypes.Add(new DxfLineType(ContinuousLineType)
            {
                Description = "Solid line"
            });
        }

        if (!hasDashed)
        {
            var dashed = new DxfLineType(DashedLineType)
            {
                Description = "Dashed __ __ __",
                TotalPatternLength = 9.0
            };
            dashed.Elements.Add(new DxfLineTypeElement { DashDotSpaceLength = 6.0 });
            dashed.Elements.Add(new DxfLineTypeElement { DashDotSpaceLength = -3.0 });
            dxf.LineTypes.Add(dashed);
        }

        if (!hasCenter)
        {
            var center = new DxfLineType(CenterLineType)
            {
                Description = "Center ____ _ ____ _ ____",
                TotalPatternLength = 20.0
            };
            center.Elements.Add(new DxfLineTypeElement { DashDotSpaceLength = 12.0 });
            center.Elements.Add(new DxfLineTypeElement { DashDotSpaceLength = -2.5 });
            center.Elements.Add(new DxfLineTypeElement { DashDotSpaceLength = 3.0 });
            center.Elements.Add(new DxfLineTypeElement { DashDotSpaceLength = -2.5 });
            dxf.LineTypes.Add(center);
        }
    }

    private static void ConfigureLayers(DxfFile dxf)
    {
        dxf.Layers.Add(new DxfLayer(VisibleEdgesLayer)
        {
            Color = DxfColor.FromIndex(7),
            LineTypeName = ContinuousLineType
        });
        dxf.Layers.Add(new DxfLayer(HiddenEdgesLayer)
        {
            Color = DxfColor.FromIndex(8),
            LineTypeName = DashedLineType
        });
        dxf.Layers.Add(new DxfLayer(CenterlinesLayer)
        {
            Color = DxfColor.FromIndex(1),
            LineTypeName = CenterLineType
        });
        dxf.Layers.Add(new DxfLayer(DimensionsLayer)
        {
            Color = DxfColor.FromIndex(7),
            LineTypeName = ContinuousLineType
        });
        dxf.Layers.Add(new DxfLayer(TitleBlockLayer)
        {
            Color = DxfColor.FromIndex(7),
            LineTypeName = ContinuousLineType
        });
    }

    private static void DrawFrontView(
        DxfFile dxf,
        double ox,
        double oy,
        double l1,
        double l2,
        double t,
        double r,
        double outerR,
        double holeD,
        double[] horizontalHoleXs,
        double[] verticalHoleYs,
        double firstHoleCentre,
        double verticalLastHoleCentre,
        double verticalPitch)
    {
        // Visible outline (exact 2D equivalent of ModelGenerator.cs profile).
        AddLine(dxf, ox + outerR, oy, ox + l2, oy, VisibleEdgesLayer);
        AddLine(dxf, ox + l2, oy, ox + l2, oy + t, VisibleEdgesLayer);
        AddLine(dxf, ox + l2, oy + t, ox + outerR, oy + t, VisibleEdgesLayer);
        AddArc(dxf, ox + outerR, oy + outerR, r, 180.0, 270.0, VisibleEdgesLayer);
        AddLine(dxf, ox + t, oy + outerR, ox + t, oy + l1, VisibleEdgesLayer);
        AddLine(dxf, ox + t, oy + l1, ox, oy + l1, VisibleEdgesLayer);
        AddLine(dxf, ox, oy + l1, ox, oy + outerR, VisibleEdgesLayer);
        AddArc(dxf, ox + outerR, oy + outerR, outerR, 180.0, 270.0, VisibleEdgesLayer);

        // Bend center crosshairs.
        double bendCx = ox + outerR;
        double bendCy = oy + outerR;
        double crossHalf = Math.Max(4.0, r * 0.8);
        AddLine(dxf, bendCx - crossHalf, bendCy, bendCx + crossHalf, bendCy, CenterlinesLayer);
        AddLine(dxf, bendCx, bendCy - crossHalf, bendCx, bendCy + crossHalf, CenterlinesLayer);

        // Vertical-leg hole axes (projected through thickness T along X).
        foreach (double y in verticalHoleYs)
        {
            AddLine(dxf, ox - 3.5, oy + y, ox + t + 3.5, oy + y, CenterlinesLayer);
        }

        // Horizontal-leg hole axes (projected through thickness T along Y).
        foreach (double x in horizontalHoleXs)
        {
            AddLine(dxf, ox + x, oy - 3.5, ox + x, oy + t + 3.5, CenterlinesLayer);
        }

        // Left side: vertical-leg hole chain + overall L1.
        double chainX = ox - 16.0;
        AddVerticalDimension(dxf, ox, oy, oy + verticalHoleYs[0], chainX, FormatDimensionMm(verticalHoleYs[0]));
        for (int i = 0; i < verticalHoleYs.Length - 1; i++)
        {
            double y1 = oy + verticalHoleYs[i];
            double y2 = oy + verticalHoleYs[i + 1];
            AddVerticalDimension(dxf, ox, y1, y2, chainX,
                FormatDimensionMm(verticalHoleYs[i + 1] - verticalHoleYs[i]));
        }
        double lastY = oy + verticalHoleYs[^1];
        AddVerticalDimension(dxf, ox, lastY, oy + l1, chainX, FormatDimensionMm(l1 - verticalHoleYs[^1]));

        double overallL1X = ox - 32.0;
        AddVerticalDimension(dxf, ox, oy, oy + l1, overallL1X, $"L1={FormatDimensionMm(l1)}");

        // Bottom of Front view: overall L2.
        AddHorizontalDimension(dxf, ox, ox + l2, oy, oy - 13.0, $"L2={FormatDimensionMm(l2)}");

        // Top of vertical leg: thickness T.
        AddHorizontalDimension(dxf, ox, ox + t, oy + l1, oy + l1 + 10.0, $"T={FormatDimensionMm(t)}");

        // Inner and outer bend radius callouts.
        double innerAngleRad = 225.0 * Math.PI / 180.0;
        double innerArcX = bendCx + r * Math.Cos(innerAngleRad);
        double innerArcY = bendCy + r * Math.Sin(innerAngleRad);
        double innerTextX = bendCx + Math.Max(22.0, outerR + 12.0);
        double innerTextY = bendCy + Math.Max(22.0, outerR + 12.0);
        AddLeader(dxf, innerArcX, innerArcY, innerTextX, innerTextY, innerTextX + 24.0,
            $"R{FormatDimensionMm(r)} INNER (90 DEG)");

        double outerAngleRad = 215.0 * Math.PI / 180.0;
        double outerArcX = bendCx + outerR * Math.Cos(outerAngleRad);
        double outerArcY = bendCy + outerR * Math.Sin(outerAngleRad);
        double outerTextX = bendCx + Math.Max(22.0, outerR + 12.0);
        double outerTextY = bendCy + Math.Max(13.0, outerR + 3.0);
        AddLeader(dxf, outerArcX, outerArcY, outerTextX, outerTextY, outerTextX + 24.0,
            $"R{FormatDimensionMm(outerR)} OUTER");

        // Vertical-leg hole pattern callout (referencing top vertical-leg hole).
        double topHoleY = oy + verticalHoleYs[^1];
        double calloutX = ox + t + 26.0;
        double calloutY = topHoleY + 4.0;
        AddLeader(dxf, ox + t, topHoleY, calloutX, calloutY, calloutX + 44.0,
            $"{verticalHoleYs.Length}x \u00D8{FormatDimensionMm(holeD)} THRU (V-LEG)");
        AddText(dxf, calloutX + 2.0, calloutY - 5.0, SmallTextHeight,
            $"1ST={FormatDimensionMm(firstHoleCentre)}, LAST={FormatDimensionMm(verticalLastHoleCentre)}",
            DimensionsLayer);
        if (verticalHoleYs.Length > 1)
        {
            AddText(dxf, calloutX + 2.0, calloutY - 9.5, SmallTextHeight,
                $"PITCH={FormatDimensionMm(verticalPitch)}", DimensionsLayer);
        }

        // View label.
        AddCenteredText(dxf, ox + l2 / 2.0, oy - 24.0, ViewLabelHeight,
            "FRONT VIEW (L-BRACKET PROFILE)", DimensionsLayer);
    }

    private static void DrawTopView(
        DxfFile dxf,
        double ox,
        double oy,
        double l2,
        double w,
        double t,
        double r,
        double outerR,
        double holeD,
        double holeR,
        double[] horizontalHoleXs,
        double firstHoleCentre,
        double horizontalLastHoleCentre,
        double horizontalPitch)
    {
        // Outer footprint rectangle.
        AddLine(dxf, ox, oy, ox + l2, oy, VisibleEdgesLayer);
        AddLine(dxf, ox + l2, oy, ox + l2, oy + w, VisibleEdgesLayer);
        AddLine(dxf, ox + l2, oy + w, ox, oy + w, VisibleEdgesLayer);
        AddLine(dxf, ox, oy + w, ox, oy, VisibleEdgesLayer);

        // Internal projection edges from vertical leg thickness (X = T) and bend tangent (X = R + T).
        AddLine(dxf, ox + t, oy, ox + t, oy + w, VisibleEdgesLayer);
        AddLine(dxf, ox + outerR, oy, ox + outerR, oy + w, VisibleEdgesLayer);

        // Horizontal-leg mounting holes (true circles on VISIBLE_EDGES + crosshairs on CENTERLINES).
        double holeCy = oy + w / 2.0;
        AddLine(dxf, ox - 4.0, holeCy, ox + l2 + 4.0, holeCy, CenterlinesLayer);

        foreach (double x in horizontalHoleXs)
        {
            double cx = ox + x;
            AddCircle(dxf, cx, holeCy, holeR, VisibleEdgesLayer);
            double tick = holeR + 4.0;
            AddLine(dxf, cx, holeCy - tick, cx, holeCy + tick, CenterlinesLayer);
        }

        // Right side: bracket width W.
        AddVerticalDimension(dxf, ox + l2, oy, oy + w, ox + l2 + 16.0, $"W={FormatDimensionMm(w)}");

        // Bottom: horizontal-leg hole chain + overall L2.
        double chainY = oy - 13.0;
        AddHorizontalDimension(dxf, ox, ox + horizontalHoleXs[0], oy, chainY,
            FormatDimensionMm(horizontalHoleXs[0]));
        for (int i = 0; i < horizontalHoleXs.Length - 1; i++)
        {
            double x1 = ox + horizontalHoleXs[i];
            double x2 = ox + horizontalHoleXs[i + 1];
            AddHorizontalDimension(dxf, x1, x2, oy, chainY,
                FormatDimensionMm(horizontalHoleXs[i + 1] - horizontalHoleXs[i]));
        }
        double lastX = ox + horizontalHoleXs[^1];
        AddHorizontalDimension(dxf, lastX, ox + l2, oy, chainY,
            FormatDimensionMm(l2 - horizontalHoleXs[^1]));

        AddHorizontalDimension(dxf, ox, ox + l2, oy, oy - 24.0, $"L2={FormatDimensionMm(l2)}");

        // Horizontal-leg hole diameter callout with leader to rightmost hole.
        double leaderStartX = ox + horizontalHoleXs[^1] + holeR * Math.Cos(Math.PI / 4.0);
        double leaderStartY = holeCy + holeR * Math.Sin(Math.PI / 4.0);
        double leaderKneeX = ox + l2 + 8.0;
        double leaderKneeY = oy + w + 8.0;
        AddLeader(dxf, leaderStartX, leaderStartY, leaderKneeX, leaderKneeY, leaderKneeX + 36.0,
            $"{horizontalHoleXs.Length}x \u00D8{FormatDimensionMm(holeD)} THRU (H-LEG)");
        AddText(dxf, leaderKneeX + 2.0, leaderKneeY - 5.0, SmallTextHeight,
            $"1ST={FormatDimensionMm(firstHoleCentre)}, LAST={FormatDimensionMm(horizontalLastHoleCentre)}",
            DimensionsLayer);
        if (horizontalHoleXs.Length > 1)
        {
            AddText(dxf, leaderKneeX + 2.0, leaderKneeY - 9.5, SmallTextHeight,
                $"PITCH={FormatDimensionMm(horizontalPitch)}", DimensionsLayer);
        }

        // View label.
        AddCenteredText(dxf, ox + l2 / 2.0, oy - 34.0, ViewLabelHeight,
            "TOP VIEW (HORIZONTAL LEG)", DimensionsLayer);
    }

    private static void DrawBorderAndTitleBlock(
        DxfFile dxf,
        double sheetWidth,
        double sheetHeight,
        double tbX,
        double tbY,
        double tbW,
        double rowH,
        BracketParameters bracket,
        double outerR,
        double[] horizontalHoleXs,
        double[] verticalHoleYs,
        double horizontalPitch,
        double verticalPitch,
        double massGrams)
    {
        // Outer drawing border.
        AddRectangle(dxf, 0.0, 0.0, sheetWidth, sheetHeight, TitleBlockLayer);
        AddRectangle(dxf, 4.0, 4.0, sheetWidth - 8.0, sheetHeight - 8.0, TitleBlockLayer);

        (string Label, string Value)[] rows =
        {
            ("DRAWING TITLE", "L-Bracket Engineering Drawing"),
            ("PART NAME", "Rounded L-Bracket"),
            ("UNITS / SCALE / DATE",
                $"mm / 1:1 / {DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"),
            ("LEG 1 LENGTH (L1)", $"{bracket.Leg1LengthMm:F2} mm"),
            ("LEG 2 LENGTH (L2)", $"{bracket.Leg2LengthMm:F2} mm"),
            ("WIDTH (W)", $"{bracket.WidthMm:F2} mm"),
            ("THICKNESS (T)", $"{bracket.ThicknessMm:F2} mm"),
            ("INNER BEND RADIUS (R)", $"{bracket.BendRadiusMm:F2} mm"),
            ("OUTER BEND RADIUS", $"{outerR:F2} mm"),
            ("HOLE DIAMETER (D)", $"{bracket.HoleDiameterMm:F2} mm"),
            ("HOLES PER LEG", $"{bracket.HolesPerLeg} ({bracket.HolesPerLeg * 2} total)"),
            ("H-LEG PITCH / 1ST / LAST", $"{horizontalPitch:F2} / {horizontalHoleXs[0]:F2} / {horizontalHoleXs[^1]:F2} mm"),
            ("V-LEG PITCH / 1ST / LAST", $"{verticalPitch:F2} / {verticalHoleYs[0]:F2} / {verticalHoleYs[^1]:F2} mm"),
            ("MATERIAL / MASS", $"Steel / {massGrams:F2} g")
        };

        double headerH = 10.0;
        double totalH = headerH + rows.Length * rowH;
        double labelColW = 52.0;

        // Outer box of title block.
        AddRectangle(dxf, tbX, tbY, tbW, totalH, TitleBlockLayer);

        // Header strip.
        double headerBottomY = tbY + totalH - headerH;
        AddLine(dxf, tbX, headerBottomY, tbX + tbW, headerBottomY, TitleBlockLayer);
        AddCenteredText(dxf, tbX + tbW / 2.0, headerBottomY + 3.2, 3.6, "TITLE BLOCK", TitleBlockLayer);

        // Vertical divider between label and value columns.
        AddLine(dxf, tbX + labelColW, tbY, tbX + labelColW, headerBottomY, TitleBlockLayer);

        for (int i = 0; i < rows.Length; i++)
        {
            double rowTopY = headerBottomY - i * rowH;
            double rowBottomY = rowTopY - rowH;
            if (i < rows.Length - 1)
            {
                AddLine(dxf, tbX, rowBottomY, tbX + tbW, rowBottomY, TitleBlockLayer);
            }

            double textY = rowBottomY + 2.3;
            AddText(dxf, tbX + 2.0, textY, 2.5, rows[i].Label, TitleBlockLayer);
            AddText(dxf, tbX + labelColW + 2.0, textY, 2.6, rows[i].Value, TitleBlockLayer);
        }
    }

    private static void AddHorizontalDimension(
        DxfFile dxf,
        double x1,
        double x2,
        double featureY,
        double dimY,
        string label)
    {
        if (x2 < x1)
        {
            (x1, x2) = (x2, x1);
        }

        double dir = dimY >= featureY ? 1.0 : -1.0;

        // Extension lines.
        AddLine(dxf, x1, featureY + dir * ExtensionGap, x1, dimY + dir * ExtensionOvershoot, DimensionsLayer);
        AddLine(dxf, x2, featureY + dir * ExtensionGap, x2, dimY + dir * ExtensionOvershoot, DimensionsLayer);

        // Dimension line.
        AddLine(dxf, x1, dimY, x2, dimY, DimensionsLayer);

        double span = x2 - x1;
        if (span >= ArrowLength * 2.2)
        {
            // Inside arrowheads.
            AddArrowhead(dxf, x1, dimY, 1.0, 0.0, DimensionsLayer);
            AddArrowhead(dxf, x2, dimY, -1.0, 0.0, DimensionsLayer);
        }
        else
        {
            // Outside arrows for small spans (e.g., thickness T).
            double stub = ArrowLength * 2.5;
            AddLine(dxf, x1 - stub, dimY, x1, dimY, DimensionsLayer);
            AddLine(dxf, x2, dimY, x2 + stub, dimY, DimensionsLayer);
            AddArrowhead(dxf, x1, dimY, -1.0, 0.0, DimensionsLayer);
            AddArrowhead(dxf, x2, dimY, 1.0, 0.0, DimensionsLayer);
        }

        double labelOffsetY = dir > 0 ? dimY + 1.8 : dimY - TextHeight - 1.5;
        AddCenteredText(dxf, (x1 + x2) / 2.0, labelOffsetY, TextHeight, label, DimensionsLayer);
    }

    private static void AddVerticalDimension(
        DxfFile dxf,
        double featureX,
        double y1,
        double y2,
        double dimX,
        string label)
    {
        if (y2 < y1)
        {
            (y1, y2) = (y2, y1);
        }

        double dir = dimX >= featureX ? 1.0 : -1.0;

        // Extension lines.
        AddLine(dxf, featureX + dir * ExtensionGap, y1, dimX + dir * ExtensionOvershoot, y1, DimensionsLayer);
        AddLine(dxf, featureX + dir * ExtensionGap, y2, dimX + dir * ExtensionOvershoot, y2, DimensionsLayer);

        // Dimension line.
        AddLine(dxf, dimX, y1, dimX, y2, DimensionsLayer);

        // Arrowheads.
        AddArrowhead(dxf, dimX, y1, 0.0, 1.0, DimensionsLayer);
        AddArrowhead(dxf, dimX, y2, 0.0, -1.0, DimensionsLayer);

        // Rotated label parallel to vertical dimension line.
        double textX = dir > 0 ? dimX + TextHeight + 1.8 : dimX - 1.8;
        double textY = (y1 + y2) / 2.0 - label.Length * TextHeight * 0.28;
        AddText(dxf, textX, textY, TextHeight, label, DimensionsLayer, rotationDeg: 90.0);
    }

    private static void AddLeader(
        DxfFile dxf,
        double targetX,
        double targetY,
        double kneeX,
        double kneeY,
        double endX,
        string label)
    {
        AddLine(dxf, targetX, targetY, kneeX, kneeY, DimensionsLayer);
        AddLine(dxf, kneeX, kneeY, endX, kneeY, DimensionsLayer);

        double dx = kneeX - targetX;
        double dy = kneeY - targetY;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len > 1e-6)
        {
            AddArrowhead(dxf, targetX, targetY, dx / len, dy / len, DimensionsLayer);
        }

        double textStartX = Math.Min(kneeX, endX) + 1.5;
        AddText(dxf, textStartX, kneeY + 1.5, SmallTextHeight, label, DimensionsLayer);
    }

    private static void AddArrowhead(
        DxfFile dxf,
        double tipX,
        double tipY,
        double dirX,
        double dirY,
        string layer)
    {
        // Unit normal perpendicular to direction (dirX, dirY).
        double nx = -dirY;
        double ny = dirX;

        double baseX = tipX + dirX * ArrowLength;
        double baseY = tipY + dirY * ArrowLength;

        double leftX = baseX + nx * ArrowHalfWidth;
        double leftY = baseY + ny * ArrowHalfWidth;
        double rightX = baseX - nx * ArrowHalfWidth;
        double rightY = baseY - ny * ArrowHalfWidth;

        // Solid filled triangle rendered reliably across all DXF viewers.
        var solid = new DxfSolid
        {
            FirstCorner = new DxfPoint(tipX, tipY, 0.0),
            SecondCorner = new DxfPoint(leftX, leftY, 0.0),
            ThirdCorner = new DxfPoint(rightX, rightY, 0.0),
            FourthCorner = new DxfPoint(rightX, rightY, 0.0),
            Layer = layer
        };
        dxf.Entities.Add(solid);
    }

    private static void AddRectangle(
        DxfFile dxf,
        double x,
        double y,
        double width,
        double height,
        string layer)
    {
        AddLine(dxf, x, y, x + width, y, layer);
        AddLine(dxf, x + width, y, x + width, y + height, layer);
        AddLine(dxf, x + width, y + height, x, y + height, layer);
        AddLine(dxf, x, y + height, x, y, layer);
    }

    private static void AddLine(DxfFile dxf, double x1, double y1, double x2, double y2, string layer)
    {
        dxf.Entities.Add(new DxfLine(new DxfPoint(x1, y1, 0.0), new DxfPoint(x2, y2, 0.0))
        {
            Layer = layer
        });
    }

    private static void AddArc(
        DxfFile dxf,
        double cx,
        double cy,
        double radius,
        double startAngleDeg,
        double endAngleDeg,
        string layer)
    {
        dxf.Entities.Add(new DxfArc(new DxfPoint(cx, cy, 0.0), radius, startAngleDeg, endAngleDeg)
        {
            Layer = layer
        });
    }

    private static void AddCircle(DxfFile dxf, double cx, double cy, double radius, string layer)
    {
        dxf.Entities.Add(new DxfCircle(new DxfPoint(cx, cy, 0.0), radius)
        {
            Layer = layer
        });
    }

    private static void AddText(
        DxfFile dxf,
        double x,
        double y,
        double height,
        string value,
        string layer,
        double rotationDeg = 0.0)
    {
        dxf.Entities.Add(new DxfText(new DxfPoint(x, y, 0.0), height, value)
        {
            Layer = layer,
            Rotation = rotationDeg
        });
    }

    private static void AddCenteredText(
        DxfFile dxf,
        double centerX,
        double y,
        double height,
        string value,
        string layer)
    {
        double estimatedWidth = value.Length * height * 0.58;
        AddText(dxf, centerX - estimatedWidth / 2.0, y, height, value, layer);
    }

    private static string FormatMm(double value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string FormatDimensionMm(double value) => $"{FormatMm(value)} mm";
}
