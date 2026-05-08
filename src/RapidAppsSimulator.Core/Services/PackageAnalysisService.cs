using System.Globalization;
using System.Text.RegularExpressions;
using RapidAppsSimulator.Core.Models;
using RapidAppsSimulator.Core.Repositories;

namespace RapidAppsSimulator.Core.Services;

/// <summary>
/// Implements the BGA-package-extraction skill from CLAUDE.md.
/// Pipeline:
///   1. Read PDF (via repository).
///   2. Pick the page most likely to contain the package outline drawing
///      (page with the most circular shapes).
///   3. Detect ball circles by clustering shapes by bbox size.
///   4. Cluster ball centers into rows and columns.
///   5. Detect row-parity staggering (hex layout).
///   6. Build the grid and identify missing positions.
///   7. Extract body width/height, pitch, and ball Ø from text using regex
///      (multi-value mean rule applied where multiple numerics are found).
///   8. Identify origin pin / corner from text callouts.
/// </summary>
public sealed class PackageAnalysisService : IPackageAnalysisService
{
    private readonly IPdfRepository _pdfRepo;
    private static readonly HashSet<char> JedecSkip = new() { 'I', 'O', 'Q', 'S', 'X', 'Z' };

    public PackageAnalysisService(IPdfRepository pdfRepo) => _pdfRepo = pdfRepo;

    public AnalysisResult Analyze(string pdfPath)
    {
        var diagnostics = new List<string>();
        var doc = _pdfRepo.Read(pdfPath);

        // Find the (page, ball-size) candidate that produces the most uniform grid.
        // For each page, group its Circle-classified shapes by rounded bbox size,
        // try each size as a ball candidate (count >= 4), cluster into rows/cols,
        // and score by spacing uniformity.
        var bestCandidate = FindBestBallCandidate(doc, diagnostics);
        if (bestCandidate == null)
        {
            diagnostics.Add("No page produced a usable ball grid.");
            return EmptyResult(pdfPath, diagnostics);
        }

        var drawingPage = bestCandidate.Page;
        var balls = bestCandidate.Balls;
        var rowCenters = bestCandidate.RowCenters;
        var colCenters = bestCandidate.ColCenters;
        diagnostics.Add($"Drawing page: {drawingPage.PageNumber} | ball size {bestCandidate.BallSize:F2} pt | grid {rowCenters.Count}x{colCenters.Count}");

        // Map each ball to its (row, col) cell.
        var occupied = new HashSet<(int row, int col)>();
        foreach (var b in balls)
        {
            int row = NearestIndex(b.Cy, rowCenters);
            int col = NearestIndex(b.Cx, colCenters);
            occupied.Add((row, col));
        }

        bool isStaggered = IsRowParityStaggered(occupied, colCenters.Count);
        if (isStaggered) diagnostics.Add("Row-parity staggering detected (hex layout).");

        var halfPitchRows = DetectHalfPitchRows(rowCenters);
        if (halfPitchRows.Any())
            diagnostics.Add($"Half-pitch rows: {string.Join(",", halfPitchRows)}");

        var (cells, missing, ballCount) = BuildGrid(rowCenters.Count, colCenters.Count, occupied, isStaggered, halfPitchRows);
        var layout = new GridLayout
        {
            Rows = rowCenters.Count,
            Columns = colCenters.Count,
            Cells = cells,
            IsStaggered = isStaggered,
        };

        // Calibrate scale from the median col spacing & a known reference.
        // We can derive scale once we know the spec ball Ø (extracted below).
        var allText = string.Join("\n", doc.Pages.Select(p => p.Text));
        var ballDiameter = ExtractBallDiameter(allText, diagnostics);
        var (pitchCol, pitchRow) = DerivePitches(rowCenters, colCenters, balls, ballDiameter, allText, diagnostics, isStaggered);
        var (bodyWidth, bodyHeight) = ExtractBodySize(allText, diagnostics);
        var (originPin, originCorner) = DetermineOrigin(allText, cells, missing, isStaggered, diagnostics);

        var package = new PackageModel
        {
            BallCount = ballCount,
            Rows = rowCenters.Count,
            Columns = colCenters.Count,
            PitchRow = pitchRow,
            PitchCol = pitchCol,
            RowNaming = "letters",
            ColNaming = "numbers",
            Origin = new OriginModel { Pin = originPin, Corner = originCorner },
            BodySize = new BodySizeModel { Width = bodyWidth, Height = bodyHeight },
            BallDiameter = ballDiameter,
            MissingBalls = missing.Select(c => c.Label).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList(),
        };

        return new AnalysisResult
        {
            Package = package,
            Layout = layout,
            SourcePdfPath = pdfPath,
            Diagnostics = diagnostics,
        };
    }

    private static AnalysisResult EmptyResult(string path, List<string> diagnostics) => new()
    {
        Package = new PackageModel(),
        Layout = new GridLayout { Rows = 0, Columns = 0, Cells = Array.Empty<GridCell>() },
        SourcePdfPath = path,
        Diagnostics = diagnostics,
    };

    // ---------- Ball detection ----------

    private sealed record BallPoint(double Cx, double Cy, double Width);

    private sealed class BallCandidate
    {
        public required PdfPageSnapshot Page { get; init; }
        public required double BallSize { get; init; }
        public required List<BallPoint> Balls { get; init; }
        public required List<double> RowCenters { get; init; }
        public required List<double> ColCenters { get; init; }
        public required double Score { get; init; }
    }

    private static BallCandidate? FindBestBallCandidate(PdfDocumentSnapshot doc, List<string> diagnostics)
    {
        BallCandidate? best = null;
        foreach (var page in doc.Pages)
        {
            var circles = page.Shapes.Where(s => s.Kind == ShapeKind.Circle).ToList();
            if (circles.Count < 4) continue;

            // Group by approximate bbox (width AND height clustered with 0.5 pt
            // tolerance). PdfPig may report subtly different sizes for visually-
            // identical balls (e.g. 12.24/12.36/12.96/13.08 in 2.pdf — they should
            // all be one ball-size cluster).
            var bySize = ClusterBallShapesBySize(circles)
                .Where(g => g.Shapes.Count >= 4)
                .OrderByDescending(g => g.Shapes.Count);

            // Per-page rule: drop a small-size group when its count is ~4× a
            // larger-size group's count on the same page. This kills corner-arc
            // / stencil-halftone artifacts where each ball is carved into 4
            // smaller corner-shapes. The 4× constraint is *narrow* (3.5–5.0)
            // because real ball grids can have arbitrary-ratio sub-feature
            // clusters that we don't want to suppress (e.g. 1.pdf's 1440 balls
            // alongside ~42 dimension glyphs is a 34× ratio — keep both).
            var ranked = bySize.ToList();
            var bigOnes = ranked.OrderByDescending(g => g.Size).ToList();
            var toDrop = new HashSet<SizeGroup>();
            for (int small = 0; small < ranked.Count; small++)
            {
                for (int big = 0; big < bigOnes.Count; big++)
                {
                    if (bigOnes[big].Size <= ranked[small].Size) continue;
                    if (bigOnes[big].Shapes.Count < 4) continue;
                    double ratio = ranked[small].Shapes.Count / (double)bigOnes[big].Shapes.Count;
                    if (ratio >= 3.5 && ratio <= 5.0)
                    {
                        toDrop.Add(ranked[small]);
                        break;
                    }
                }
            }
            if (toDrop.Any())
            {
                diagnostics.Add($"Page {page.PageNumber}: dropped {toDrop.Count} small-size group(s) as sub-features");
                ranked = ranked.Where(g => !toDrop.Contains(g)).ToList();
            }

            foreach (var group in ranked)
            {
                var balls = group.Shapes.Select(s => new BallPoint(s.XCenter, s.YCenter, s.Width)).ToList();
                var (rows, cols) = ClusterBallsAdaptive(balls);
                if (rows.Count < 1 || cols.Count < 1) continue;

                double uniformity = ScoreGridUniformity(balls, rows, cols);
                double weighted = uniformity * uniformity * balls.Count * Math.Sqrt(group.Size);
                diagnostics.Add($"  cand p{page.PageNumber} sz={group.Size:F2} n={balls.Count} grid={rows.Count}x{cols.Count} uni={uniformity:F2} score={weighted:F2}");

                // Page-order preference: a later page must beat the current best by
                // 50% to displace it. The PACKAGE OUTLINE (BOTTOM VIEW with A-at-bottom
                // labelling convention) usually appears first; LAND PATTERN and STENCIL
                // pages come after with potentially-inverted A-at-top convention. Without
                // this margin, slight size differences let later pages win and break the
                // row labels.
                bool replace = best == null
                    || (best.Page.PageNumber == page.PageNumber && weighted > best.Score)
                    || weighted > best.Score * 1.5;
                if (replace)
                {
                    best = new BallCandidate
                    {
                        Page = page,
                        BallSize = group.Size,
                        Balls = balls,
                        RowCenters = rows,
                        ColCenters = cols,
                        Score = weighted,
                    };
                }
            }
        }
        if (best != null)
            diagnostics.Add($"Best candidate score={best.Score:F2} (page {best.Page.PageNumber}, size {best.BallSize}, {best.Balls.Count} balls)");
        return best;
    }

    /// <summary>
    /// 0..1 score for how uniformly ball positions match a clean grid of row x col centers.
    /// Penalizes irregular spacings and outlier ball positions.
    /// </summary>
    private static double ScoreGridUniformity(List<BallPoint> balls, List<double> rows, List<double> cols)
    {
        if (rows.Count == 0 || cols.Count == 0) return 0;

        var rowSp = ConsecutiveDiffs(rows);
        var colSp = ConsecutiveDiffs(cols);

        double rowUniformity = SpacingUniformity(rowSp);
        double colUniformity = SpacingUniformity(colSp);

        // Penalize when very few balls form a clean grid (e.g., 4 random points)
        // by requiring the count >= rows*cols * 0.3 to score well.
        double fillRatio = balls.Count / (double)Math.Max(1, rows.Count * cols.Count);
        double fillFactor = Math.Min(1.0, fillRatio * 1.5);

        return rowUniformity * colUniformity * fillFactor;
    }

    private static double SpacingUniformity(List<double> spacings)
    {
        if (spacings.Count == 0) return 1.0;     // single row/col is fine
        if (spacings.Count == 1) return 1.0;

        // Use the *mode* spacing (most common, rounded to 0.25 pt) — robust to
        // alternating-spacing artifacts (e.g. corner-arc primitives produce
        // spacings like 2, 8, 2, 8 ... which all deviate from a naive median by ~60%).
        var rounded = spacings.Select(s => Math.Round(s * 4) / 4.0).ToList();
        var modeGroup = rounded.GroupBy(v => v)
                               .OrderByDescending(g => g.Count())
                               .First();
        double mode = modeGroup.Key;
        if (mode <= 0) return 0;

        // Count spacings within 25% of the mode.
        int near = spacings.Count(s => Math.Abs(s - mode) / mode < 0.25);
        return near / (double)spacings.Count;
    }

    private sealed class SizeGroup
    {
        public required double Size { get; init; }
        public required List<PdfShape> Shapes { get; init; }
    }

    /// <summary>
    /// Cluster shapes into ball-size groups, allowing 0.5-pt tolerance in both
    /// width and height. PdfPig sometimes reports subtly-different bbox sizes
    /// for visually-identical balls due to subpixel path geometry — those
    /// must end up in the same group.
    /// </summary>
    private static List<SizeGroup> ClusterBallShapesBySize(List<PdfShape> shapes)
    {
        // 0.13 pt tolerance: captures 2.pdf's 0.12-pt width variation across
        // visually-identical balls, but doesn't pull in unrelated nearby sizes
        // (e.g. 17.72 vs 17.46 in 8.pdf, or stray 2.85-pt glyphs in 1.pdf).
        const double tol = 0.13;
        var groups = new List<List<PdfShape>>();
        foreach (var s in shapes.OrderBy(s => s.Width).ThenBy(s => s.Height))
        {
            var found = false;
            foreach (var g in groups)
            {
                var rep = g[0];
                if (Math.Abs(s.Width - rep.Width) <= tol && Math.Abs(s.Height - rep.Height) <= tol)
                {
                    g.Add(s); found = true; break;
                }
            }
            if (!found) groups.Add(new() { s });
        }
        return groups
            .Select(g => new SizeGroup
            {
                Size = g.Average(s => s.Width),
                Shapes = g,
            })
            .ToList();
    }

    // ---------- Grid clustering ----------

    private static List<double> Cluster1D(IList<double> values, double tol)
    {
        if (values.Count == 0) return new();
        var sorted = values.OrderBy(v => v).ToList();
        var clusters = new List<List<double>> { new() { sorted[0] } };
        for (int i = 1; i < sorted.Count; i++)
        {
            // Compare against the cluster centroid (running mean) instead of the
            // last element — prevents clusters from drifting via small consecutive
            // diffs when balls have ~0.5 pt placement noise.
            var c = clusters[^1];
            double centroid = c.Average();
            if (Math.Abs(sorted[i] - centroid) < tol)
                c.Add(sorted[i]);
            else
                clusters.Add(new() { sorted[i] });
        }
        // Drop sparse outlier clusters: a cluster with <= 25% of the median cluster
        // count is treated as noise (e.g. stray non-grid shapes that happened to be
        // the same size as the balls).
        if (clusters.Count > 4)
        {
            var counts = clusters.Select(c => c.Count).OrderBy(n => n).ToList();
            int medianCount = counts[counts.Count / 2];
            int threshold = Math.Max(1, medianCount / 4);
            clusters.RemoveAll(c => c.Count < threshold);
        }
        return clusters.Select(c => c.Average()).ToList();
    }

    /// <summary>
    /// Cluster ball centers into row/col positions with an adaptive tolerance
    /// derived from the median consecutive-position spacing. This handles cases
    /// where ball centers drift by ~1 pt within a column due to drawing
    /// imprecision but adjacent columns are 4-15 pt apart.
    ///
    /// Also detects corner-arc patterns: when each ball is drawn as a rounded
    /// square with 4 separate corner-arcs, the cluster yields 2× the expected
    /// rows and cols with alternating "within-ball" / "between-balls" spacings.
    /// In that case we merge each pair of consecutive clusters into one ball
    /// position.
    /// </summary>
    private static (List<double> rows, List<double> cols) ClusterBallsAdaptive(List<BallPoint> balls)
    {
        var xs = balls.Select(b => b.Cx).OrderBy(v => v).ToList();
        var ys = balls.Select(b => b.Cy).OrderBy(v => v).ToList();

        double colTol = EstimateClusterTolerance(xs);
        double rowTol = EstimateClusterTolerance(ys);

        var cols = Cluster1D(xs, colTol);
        var rows = Cluster1D(ys, rowTol);

        cols = MergePairsIfAlternating(cols);
        rows = MergePairsIfAlternating(rows);
        return (rows, cols);
    }

    /// <summary>
    /// If the spacings alternate small / large (e.g. corner-arc layout where
    /// each ball contributes 2 entries per axis), pair them up: the resulting
    /// centers are the midpoints of consecutive pairs.
    /// </summary>
    private static List<double> MergePairsIfAlternating(List<double> centers)
    {
        if (centers.Count < 4 || centers.Count % 2 != 0) return centers;
        var spacings = ConsecutiveDiffs(centers);
        if (spacings.Count < 3) return centers;
        // Detect alternating: small[0], large[1], small[2], large[3], ...
        // (or large/small). Test that even-index spacings cluster together
        // and odd-index spacings cluster together with a clear gap between.
        var even = new List<double>();
        var odd = new List<double>();
        for (int i = 0; i < spacings.Count; i++)
            (i % 2 == 0 ? even : odd).Add(spacings[i]);
        if (!even.Any() || !odd.Any()) return centers;
        double mEven = Median(even), mOdd = Median(odd);
        double smaller = Math.Min(mEven, mOdd), larger = Math.Max(mEven, mOdd);
        if (smaller <= 0) return centers;
        // Only merge when the two groups differ substantially (≥ 2× ratio)
        // AND each group is internally consistent (within 30% of its median).
        if (larger / smaller < 2.0) return centers;
        bool evenConsistent = even.All(v => Math.Abs(v - mEven) <= mEven * 0.3);
        bool oddConsistent = odd.All(v => Math.Abs(v - mOdd) <= mOdd * 0.3);
        if (!evenConsistent || !oddConsistent) return centers;

        // Pair adjacent clusters into one ball center each.
        var merged = new List<double>();
        for (int i = 0; i + 1 < centers.Count; i += 2)
            merged.Add((centers[i] + centers[i + 1]) / 2);
        return merged;
    }

    private static double EstimateClusterTolerance(List<double> sortedVals)
    {
        // Find median of POSITIVE consecutive diffs as the grid pitch estimate.
        // Use 40% of that as the clustering tolerance.
        var diffs = new List<double>();
        for (int i = 1; i < sortedVals.Count; i++)
        {
            var d = sortedVals[i] - sortedVals[i - 1];
            if (d > 0.5) diffs.Add(d);
        }
        if (diffs.Count == 0) return 2.0;
        // Compute mode-ish: median of the smallest 80% (excluding outliers).
        diffs.Sort();
        int trim = (int)(diffs.Count * 0.8);
        if (trim < 1) trim = diffs.Count;
        var trimmed = diffs.Take(trim).ToList();
        var med = trimmed[trimmed.Count / 2];
        return Math.Max(1.5, med * 0.4);
    }

    private static int NearestIndex(double value, IList<double> centers)
    {
        int best = 0;
        double bestDelta = double.MaxValue;
        for (int i = 0; i < centers.Count; i++)
        {
            var d = Math.Abs(centers[i] - value);
            if (d < bestDelta) { bestDelta = d; best = i; }
        }
        return best;
    }

    // ---------- Layout shape detection ----------

    private static bool IsRowParityStaggered(HashSet<(int row, int col)> occupied, int nCols)
    {
        if (nCols < 2) return false;
        var byRow = occupied.GroupBy(t => t.row).ToList();
        if (byRow.Count < 2) return false;
        // Each row's occupied cols must share the same parity.
        var parities = byRow
            .Select(g => g.Select(t => t.col % 2).Distinct().ToList())
            .ToList();
        if (parities.Any(p => p.Count != 1)) return false;
        // And there must be both parities represented across rows
        // (otherwise it's just an every-other-col regular layout).
        var distinct = parities.SelectMany(p => p).Distinct().Count();
        return distinct == 2;
    }

    // ---------- Grid build + missing identification ----------

    private static (List<GridCell> cells, List<GridCell> missing, int ballCount) BuildGrid(
        int rows, int cols, HashSet<(int row, int col)> occupied, bool isStaggered,
        HashSet<int> halfPitchRowIndexes)
    {
        var cells = new List<GridCell>(rows * cols);
        var missing = new List<GridCell>();
        int ballCount = 0;
        for (int r = 0; r < rows; r++)
        {
            bool isHalfPitch = halfPitchRowIndexes.Contains(r);
            for (int c = 0; c < cols; c++)
            {
                bool hasBall = occupied.Contains((r, c));
                var label = ToLabel(r, c, rows);
                var state = hasBall ? CellState.Populated : CellState.Missing;
                var cell = new GridCell { RowIndex = r, ColumnIndex = c, Label = label, State = state };
                cells.Add(cell);
                if (hasBall)
                {
                    ballCount++;
                }
                else
                {
                    // Half-pitch row rule: edge cells (col 0 and last col) on a
                    // half-pitch row are non-existent positions, not missing.
                    if (isHalfPitch && (c == 0 || c == cols - 1))
                        continue;
                    missing.Add(cell);
                }
            }
        }
        return (cells, missing, ballCount);
    }

    /// <summary>
    /// Detect rows whose y-spacing to BOTH neighbors is less than 70% of the
    /// median row spacing — these sit at half-pitch and their edge columns are
    /// non-existent (per the skill).
    /// </summary>
    private static HashSet<int> DetectHalfPitchRows(List<double> rowCenters)
    {
        var result = new HashSet<int>();
        if (rowCenters.Count < 3) return result;
        var diffs = ConsecutiveDiffs(rowCenters);
        var med = Median(diffs);
        for (int i = 1; i < rowCenters.Count - 1; i++)
        {
            double prev = rowCenters[i] - rowCenters[i - 1];
            double next = rowCenters[i + 1] - rowCenters[i];
            if (prev < med * 0.7 && next < med * 0.7)
                result.Add(i);
        }
        return result;
    }

    public static string ToLabel(int rowIdx, int colIdx, int totalRows)
    {
        // Row 0 = top of bottom-view => last letter of the JEDEC sequence.
        int letterIdx = totalRows - 1 - rowIdx;
        return $"{RowLetter(letterIdx)}{colIdx + 1}";
    }

    private static string RowLetter(int idx)
    {
        // JEDEC alphabetic sequence: skip I, O, Q, S, X, Z. After Z, prefix 'A' and continue.
        var letters = new List<string>();
        foreach (var ch in "ABCDEFGHIJKLMNOPQRSTUVWXYZ")
            if (!JedecSkip.Contains(ch)) letters.Add(ch.ToString());
        foreach (var ch in "ABCDEFGHIJKLMNOPQRSTUVWXYZ")
            if (!JedecSkip.Contains(ch)) letters.Add("A" + ch);
        return idx >= 0 && idx < letters.Count ? letters[idx] : $"R{idx}";
    }

    // ---------- Dimension extraction (text-based) ----------

    private static double? ExtractBallDiameter(string text, List<string> diag)
    {
        var values = new List<double>();

        // Pattern 1: ST dimensions table row like "b 0.50 0.45 0.50 0.55 (2)".
        // Match a bare 'b' as a token followed by 2-4 small decimals. Use word
        // boundaries (PdfPig often concatenates lines so ^/(?m) is unreliable).
        foreach (Match m in Regex.Matches(text, @"(?<![A-Za-z])b\s+(0?\.\d+(?:\s+0?\.\d+){1,3})"))
        {
            foreach (var v in ExtractNumbers(m.Groups[1].Value).Take(4))
                values.Add(v);
        }

        // Patterns 2 and 3 only run if Pattern 1 didn't find anything (it's the
        // most authoritative — a typed dimensions-table row). Otherwise the
        // looser patterns can pull in spurious values like a "Mark Pad 0.084 x 0.090"
        // callout that happens to include "x" between two decimals.
        if (!values.Any())
        {
            // Pattern 2: "Ø b" or "Øb" then numbers.
            foreach (Match m in Regex.Matches(text, @"[ØøＯ]\s*b\b\s*([0-9.\s]+)"))
                values.AddRange(ExtractNumbers(m.Groups[1].Value).Take(3));

            // Pattern 3: nX immediately followed by EXACTLY 2 decimals (min/max stack).
            // PdfPig often concatenates them ("99X 0.2850.245") — we capture both
            // adjacent `0\.\d+` tokens that follow nX. Limit to 2 to avoid pulling
            // in a trailing pitch callout like "0.5 TYP".
            foreach (Match m in Regex.Matches(text, @"\d+\s*[xX]\s*[ØøＯ]?\s*(0?\.\d+)\s*[/\\]?\s*(0?\.\d+)"))
            {
                if (TryParse(m.Groups[1].Value, out var v1)) values.Add(v1);
                if (TryParse(m.Groups[2].Value, out var v2)) values.Add(v2);
            }
        }

        // Filter to plausible ball diameters: 0.05–1.5 mm.
        var plausible = values.Where(v => v > 0.05 && v < 1.5).ToList();
        if (!plausible.Any()) return null;

        var mean = Math.Round(plausible.Distinct().Average(), 4);
        diag.Add($"Ball Ø candidates: [{string.Join(", ", plausible.Distinct())}] -> mean {mean}");
        return mean;
    }

    private static (double? Width, double? Height) ExtractBodySize(string text, List<string> diag)
    {
        // ST-style: "D,E 31.00" in a table. Or "D 2.435 BSC", "E 1.735 BSC".
        // TI style: "D: Max = 4.023 mm, Min = 3.983 mm" pair.
        // Or stacked: "0.657 / 0.597" near body dim arrows (twice = square body).

        var dValues = new List<double>();
        var eValues = new List<double>();

        // TI explicit: "D: Max = X, Min = Y"
        foreach (Match m in Regex.Matches(text, @"D[:\s]+Max\s*=\s*([0-9.]+)[^,]*,\s*Min\s*=\s*([0-9.]+)"))
        {
            if (TryParse(m.Groups[1].Value, out var v1)) dValues.Add(v1);
            if (TryParse(m.Groups[2].Value, out var v2)) dValues.Add(v2);
        }
        foreach (Match m in Regex.Matches(text, @"E[:\s]+Max\s*=\s*([0-9.]+)[^,]*,\s*Min\s*=\s*([0-9.]+)"))
        {
            if (TryParse(m.Groups[1].Value, out var v1)) eValues.Add(v1);
            if (TryParse(m.Groups[2].Value, out var v2)) eValues.Add(v2);
        }

        // ST shared "D,E 31.00" — must run BEFORE the standalone D/E patterns
        // because those would otherwise match the "E" of "D,E ..." and pull in
        // the value, leaving D empty.
        if (!dValues.Any() && !eValues.Any())
        {
            foreach (Match m in Regex.Matches(text, @"D\s*,\s*E\s+([0-9.]+)"))
            {
                if (TryParse(m.Groups[1].Value, out var v))
                {
                    dValues.Add(v); eValues.Add(v);
                }
            }
        }

        // ST table line: "^D 2.935 ..." etc. Look for D and E with single nominal value.
        if (!dValues.Any())
        {
            foreach (Match m in Regex.Matches(text, @"(?m)^D\s+([0-9.]+)"))
                if (TryParse(m.Groups[1].Value, out var v) && v < 100) dValues.Add(v);
        }
        if (!eValues.Any())
        {
            foreach (Match m in Regex.Matches(text, @"(?m)^E\s+([0-9.]+)"))
                if (TryParse(m.Groups[1].Value, out var v) && v < 100) eValues.Add(v);
        }

        // ST table inline (3.pdf style): PdfPig may concatenate entire columns,
        // producing patterns like "D 2.885 2.935 2.985 2.885 2.935 2.985"
        // (DATABOOK MIN/NOM/MAX + DRAWING MIN/NOM/MAX). Match `D` or `E` as a
        // bare token followed by 1-6 small decimals.
        if (!dValues.Any())
        {
            foreach (Match m in Regex.Matches(text, @"(?<![A-Za-z])D\s+((?:[0-9]+\.[0-9]+\s*){1,6})"))
                foreach (var v in ExtractNumbers(m.Groups[1].Value).Take(6))
                    if (v < 100 && v > 0.3) dValues.Add(v);
        }
        if (!eValues.Any())
        {
            foreach (Match m in Regex.Matches(text, @"(?<![A-Za-z])E\s+((?:[0-9]+\.[0-9]+\s*){1,6})"))
                foreach (var v in ExtractNumbers(m.Groups[1].Value).Take(6))
                    if (v < 100 && v > 0.3) eValues.Add(v);
        }

        // TI MicroStar-style: "A 1.5 1.3" and "B 2.1 1.9" with body dim labels A and B,
        // typically 1-digit decimals. PdfPig may drop separators ("A1.51.3"), so we use
        // exactly one digit after the decimal to avoid eating the next-following digits.
        if (!dValues.Any() && !eValues.Any())
        {
            foreach (Match m in Regex.Matches(text, @"A(\d+\.\d)\s*(\d+\.\d)"))
            {
                if (TryParse(m.Groups[1].Value, out var v1) && TryParse(m.Groups[2].Value, out var v2)
                    && v1 < 30 && v2 < 30 && v1 > 0.5 && v2 > 0.5 && v1 > v2)
                {
                    dValues.Add(v1); dValues.Add(v2);
                }
            }
            foreach (Match m in Regex.Matches(text, @"B(\d+\.\d)\s*(\d+\.\d)"))
            {
                if (TryParse(m.Groups[1].Value, out var v1) && TryParse(m.Groups[2].Value, out var v2)
                    && v1 < 30 && v2 < 30 && v1 > 0.5 && v2 > 0.5 && v1 > v2)
                {
                    eValues.Add(v1); eValues.Add(v2);
                }
            }
        }

        // TI PowerWCSP-style (4.pdf): body dimensions appear as a stacked
        // max/min pair like "0.6570.597" (concatenated by PdfPig). The pair
        // is shown twice in the drawing — once for D and once for E. For a
        // square body the value is the same for both.
        if (!dValues.Any() && !eValues.Any())
        {
            // Match two 3-4-digit decimals concatenated, with no other digits between.
            var pairs = new List<(double Max, double Min)>();
            foreach (Match m in Regex.Matches(text, @"(0\.\d{2,4})(0\.\d{2,4})"))
            {
                if (TryParse(m.Groups[1].Value, out var v1) && TryParse(m.Groups[2].Value, out var v2))
                {
                    // Body dims must be > ~0.4 mm; this excludes pad/ball Ø stacks
                    // (e.g. "0.1750.155") and z-axis stacks (e.g. "0.100.07").
                    if (v1 > 0.4 && v1 < 30 && v2 > 0.4 && v2 < 30 && v1 > v2)
                        pairs.Add((v1, v2));
                }
            }
            // Pick the most-common pair (the body dim is repeated for both D and E).
            if (pairs.Any())
            {
                var winner = pairs.GroupBy(p => p)
                                  .OrderByDescending(g => g.Count())
                                  .First().Key;
                dValues.Add(winner.Max); dValues.Add(winner.Min);
                eValues.Add(winner.Max); eValues.Add(winner.Min);
                diag.Add($"Stacked-pair body candidates: {pairs.Count} pairs, winner ({winner.Max},{winner.Min})");
            }
        }

        double? width = null, height = null;
        if (eValues.Any())
        {
            width = Math.Round(eValues.Average(), 4);
            diag.Add($"Body width (E): {string.Join(",", eValues)} -> {width}");
        }
        if (dValues.Any())
        {
            height = Math.Round(dValues.Average(), 4);
            diag.Add($"Body height (D): {string.Join(",", dValues)} -> {height}");
        }
        return (width, height);
    }

    private static (double? PitchCol, double? PitchRow) DerivePitches(
        IList<double> rowCenters, IList<double> colCenters, IList<BallPoint> balls,
        double? specBallDiameter, string text, List<string> diag, bool isStaggered)
    {
        // For HEX/staggered layouts, text pitch ("0.5 TYP") is the within-row
        // ball-to-ball pitch, NOT the grid col pitch. The grid col pitch is
        // half of that (because the staggered offset rows insert columns at
        // half-step positions). Always derive from grid measurements for these.
        if (!isStaggered)
        {
            // For regular grids, prefer pitch from text — it's directly authoritative
            // ("0.300 BSC", "0.4 TYP", "PITCH 0.35"). Grid-derived pitch can be wrong
            // when the analyzer picked the LAND PATTERN page (pads are larger than
            // balls, so the spec-ball-Ø-based scale calibration is off).
            var pitchFromText = ExtractPitchFromText(text);
            if (pitchFromText.HasValue)
            {
                diag.Add($"Pitch from text: {pitchFromText.Value}");
                return (pitchFromText, pitchFromText);
            }
        }

        // Grid-based derivation calibrated by spec ball Ø.
        if (specBallDiameter is null || colCenters.Count < 2) return (null, null);

        var medianBallW = balls.OrderBy(b => b.Width).ElementAt(balls.Count / 2).Width;
        if (medianBallW <= 0) return (null, null);

        var scale = medianBallW / specBallDiameter.Value; // pt/mm
        diag.Add($"Scale: {scale:F2} pt/mm (from drawn ball {medianBallW} pt vs spec Ø {specBallDiameter})");

        var colSpacings = ConsecutiveDiffs(colCenters);
        var rowSpacings = ConsecutiveDiffs(rowCenters);
        double? pitchCol = colSpacings.Any() ? Math.Round(Median(colSpacings) / scale, 3) : null;
        double? pitchRow = rowSpacings.Any() ? Math.Round(Median(rowSpacings) / scale, 3) : null;
        diag.Add($"Pitch col (consecutive cols): {pitchCol}, pitch row: {pitchRow}");
        return (pitchCol, pitchRow);
    }

    private static double? ExtractPitchFromText(string text)
    {
        var candidates = new List<double>();
        // "PITCH 0.30", "0.4 mm PITCH", "PITCH:0.4"
        foreach (Match m in Regex.Matches(text, @"\bpitch\b[^0-9]{0,12}([0-9.]+)", RegexOptions.IgnoreCase))
            if (TryParse(m.Groups[1].Value, out var v) && v > 0.05 && v < 5) candidates.Add(v);
        foreach (Match m in Regex.Matches(text, @"([0-9.]+)\s*mm\s*pitch", RegexOptions.IgnoreCase))
            if (TryParse(m.Groups[1].Value, out var v) && v > 0.05 && v < 5) candidates.Add(v);
        // ST table row "e 0.300 BSC" or "e 0.300" — anchored
        foreach (Match m in Regex.Matches(text, @"(?m)^e\s+([0-9.]+)"))
            if (TryParse(m.Groups[1].Value, out var v) && v > 0.05 && v < 5) candidates.Add(v);
        // ST table row "e" not at line start (PdfPig concatenates lines).
        // Match a bare lowercase 'e' followed by a small decimal and "BSC" or
        // "TYP" or end-of-row indicator.
        foreach (Match m in Regex.Matches(text, @"(?<![A-Za-z])e\s+(0?\.\d+)\s*(?:BSC|TYP|\b)"))
            if (TryParse(m.Groups[1].Value, out var v) && v > 0.05 && v < 5) candidates.Add(v);
        // "0.X TYP" — common dimensional callout near pitch arrows.
        foreach (Match m in Regex.Matches(text, @"\b(0?\.[0-9]+)\s*TYP", RegexOptions.IgnoreCase))
            if (TryParse(m.Groups[1].Value, out var v) && v > 0.05 && v < 5) candidates.Add(v);
        // Parenthesized reference dimension "(0.35)" — typical TI LAND PATTERN style.
        foreach (Match m in Regex.Matches(text, @"\((0\.[0-9]+)\)"))
            if (TryParse(m.Groups[1].Value, out var v) && v > 0.05 && v < 5) candidates.Add(v);
        // Same value concatenated twice ("0.350.35") — pitch shown for both x and y axes.
        foreach (Match m in Regex.Matches(text, @"(0\.\d{1,4})\1"))
            if (TryParse(m.Groups[1].Value, out var v) && v > 0.05 && v < 5)
            {
                candidates.Add(v); candidates.Add(v);
            }
        if (!candidates.Any()) return null;
        // Most-frequent value (mode) — "0.4 TYP" appearing twice for x and y pitch is the common case.
        return candidates.GroupBy(v => v).OrderByDescending(g => g.Count()).First().Key;
    }

    // ---------- Origin detection ----------

    private static (string pin, string corner) DetermineOrigin(string text, List<GridCell> cells, List<GridCell> missing, bool isStaggered, List<string> diag)
    {
        // Look for textual callouts: "BALL A1 CORNER", "PIN A1 INDEX", "Pin1", etc.
        // Default to "A1" if anything ambiguous.
        bool hasA1Corner = Regex.IsMatch(text, @"BALL\s*A1\s*(PAD\s*)?CORNER", RegexOptions.IgnoreCase)
                       || Regex.IsMatch(text, @"PIN\s*A1\s*INDEX", RegexOptions.IgnoreCase);
        bool hasPin1 = Regex.IsMatch(text, @"\bPIN\s*1\b", RegexOptions.IgnoreCase)
                    || Regex.IsMatch(text, @"\bPin1\b");

        string pin = "A1";
        string corner = "A1";

        // Apply skill rule: if A1 is missing in the populated set, shift pin to the first
        // populated neighbor along row A (right, then left).
        bool a1Populated = cells.Any(c => c.Label == "A1" && c.State == CellState.Populated);
        if (!a1Populated)
        {
            var rowA = cells.Where(c => c.Label.StartsWith('A') && !char.IsLetter(c.Label[1]))
                           .OrderBy(c => c.ColumnIndex)
                           .ToList();
            var firstPopulated = rowA.FirstOrDefault(c => c.State == CellState.Populated);
            if (firstPopulated != null)
            {
                pin = firstPopulated.Label;
                corner = "A1"; // corner stays at the labeled corner even if missing
                diag.Add($"A1 is missing; pin shifted to {pin}.");
            }
        }

        if (hasA1Corner) diag.Add("Found A1 corner callout in text.");
        else if (hasPin1) diag.Add("Found Pin1 callout in text.");
        else diag.Add("No origin callout found; defaulting to A1.");

        return (pin, corner);
    }

    // ---------- Helpers ----------

    private static IEnumerable<double> ExtractNumbers(string s)
    {
        foreach (Match m in Regex.Matches(s, @"[0-9]+(?:\.[0-9]+)?"))
            if (TryParse(m.Value, out var v)) yield return v;
    }

    private static bool TryParse(string s, out double v)
        => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    private static List<double> ConsecutiveDiffs(IList<double> sortedValues)
    {
        var result = new List<double>();
        for (int i = 1; i < sortedValues.Count; i++)
            result.Add(sortedValues[i] - sortedValues[i - 1]);
        return result;
    }

    private static double Median(IList<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        int n = sorted.Count;
        return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
    }
}
