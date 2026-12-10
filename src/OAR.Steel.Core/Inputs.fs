namespace OAR.Steel

open System
open System.Globalization

/// A worksheet cell value, independent of Excel. The Excel layer converts ranges into Cell grids.
type Cell =
    | Num of float
    | Str of string
    | Blank

/// Parse the input tables on the beam sheet into domain records.
/// Column orders match the sheet tables (see comments on each function).
module Inputs =

    let private inv = CultureInfo.InvariantCulture

    let private text =
        function
        | Str s -> s.Trim()
        | Num v -> v.ToString(inv)
        | Blank -> ""

    let private optNum (row: int) (col: string) =
        function
        | Num v -> Some v
        | Blank -> None
        | Str s when s.Trim() = "" || s.Trim() = "–" || s.Trim() = "-" -> None
        | Str s ->
            match Double.TryParse(s.Trim(), NumberStyles.Float, inv) with
            | true, v -> Some v
            | _ -> failwithf "row %d: %s '%s' is not a number" row col s

    let private isBlankRow (cells: Cell[]) =
        cells |> Array.forall (fun c -> text c = "")

    /// Loads table, 8 to 10 columns:
    /// Case | Type | Description | Trib (m or m2) | Pressure (kPa) | Direct (kN/m or kN) | Start (mm) | End (mm) | [Load (ignored)] | [Dir]
    /// Dir = wind direction tag (wind cases only; blank = every direction).
    /// Magnitude = trib x pressure + direct. Line loads end up in N/mm (= kN/m), point loads in N.
    /// Rows with a blank Case are skipped. Row numbers in errors count from 1 = first data row.
    let private loadsByCase (span: float) (grid: Cell[,]) : Load list =
        if Array2D.length2 grid < 8 then failwith "loads: expected at least 8 columns (Case..End)"
        [ for i in 0 .. Array2D.length1 grid - 1 do
              let row = i + 1
              let c j = grid.[i, j]
              let cells = Array.init (min 8 (Array2D.length2 grid)) c
              let caseText = text (c 0)
              if not (isBlankRow cells) && caseText <> "" then
                  let lc =
                      match LoadCase.tryParse caseText with
                      | Some x -> x
                      | None -> failwithf "row %d: unknown case '%s' (use G, Q, Wd, Wu, Wid, Wiu)" row caseText
                  let trib = optNum row "Trib" (c 3)
                  let press = optNum row "Pressure" (c 4)
                  let direct = optNum row "Direct" (c 5) |> Option.defaultValue 0.0
                  let fromTrib =
                      match trib, press with
                      | Some t, Some p -> t * p
                      | None, None -> 0.0
                      | Some _, None -> 0.0 // trib with no pressure contributes nothing
                      | None, Some _ -> failwithf "row %d: pressure given without a trib width/area" row
                  let mag = fromTrib + direct
                  let start = optNum row "Start" (c 6)
                  let finish = optNum row "End" (c 7)
                  let kind = (text (c 1)).ToUpperInvariant()
                  let shape, magnitude =
                      match kind with
                      | "UDL"
                      | "" -> FullSpan, mag // kN/m = N/mm
                      | "PUDL" ->
                          (match start, finish with
                           | Some a, Some b when a >= 0.0 && b > a && b <= span + 1e-6 -> Partial(a, min b span), mag
                           | Some a, Some b -> failwithf "row %d: PUDL needs 0 <= start < end <= span (got %g to %g, span %g)" row a b span
                           | _ -> failwithf "row %d: PUDL needs start and end positions" row)
                      | "POINT" ->
                          (match start with
                           | Some x when x >= 0.0 && x <= span + 1e-6 -> Point(min x span), Units.kN mag
                           | Some x -> failwithf "row %d: point load position %g is outside the span (0 to %g)" row x span
                           | None -> failwithf "row %d: point load needs a position in Start" row)
                      | k -> failwithf "row %d: unknown type '%s' (use UDL, PUDL or Point)" row k
                  let dir =
                      if Array2D.length2 grid >= 10 then
                          (match c 9 with
                           | Str s -> s.Trim()
                           | _ -> "")
                      else ""
                  if dir <> "" && not (LoadCase.isWind lc) then
                      failwithf "row %d: Dir '%s' only applies to wind cases (Wd, Wu, Wid, Wiu); clear it for %s" row dir (LoadCase.name lc)
                  let load: Load =
                      { Case = lc
                        Shape = shape
                        Magnitude = magnitude
                        Description = text (c 2)
                        Dir = dir }
                  yield load ]

    /// Position and shape of a load row (shared by both table layouts)
    let private shapeOf (span: float) (row: int) (kind: string) (start: float option) (finish: float option) =
        match kind.ToUpperInvariant() with
        | "UDL"
        | "" -> FullSpan
        | "PUDL" ->
            (match start, finish with
             | Some a, Some b when a >= 0.0 && b > a && b <= span + 1e-6 -> Partial(a, min b span)
             | Some a, Some b -> failwithf "row %d: PUDL needs 0 <= start < end <= span (got %g to %g, span %g)" row a b span
             | _ -> failwithf "row %d: PUDL needs start and end positions" row)
        | "POINT" ->
            (match start with
             | Some x when x >= 0.0 && x <= span + 1e-6 -> Point(min x span)
             | Some x -> failwithf "row %d: point load position %g is outside the span (0 to %g)" row x span
             | None -> failwithf "row %d: point load needs a position in Start" row)
        | k -> failwithf "row %d: unknown type '%s' (use UDL, PUDL or Point)" row k

    /// Loads table, one row per load position with a column per case (v0.3 layout), 10 columns:
    /// Type | Trib (m or m2) | Description | G | Q | Wd | Wu | Start (mm) | End (mm) | Dir
    /// With a Trib, case values are pressures (kPa) and the load is trib x value; without one they are
    /// direct (kN/m, or kN for Point). Internal wind pressure goes in Wd (-cpi) or Wu (+cpi).
    /// Dir tags the row's wind values only. Each non-zero case value becomes one Load.
    /// Values are positive in the case direction (G, Q, Wd down; Wu up); a negative value acts the other way,
    /// e.g. a tie-down reaction from a cantilever, or a reaction linked from a beam where it is reversed.
    let loadRows (span: float) (grid: Cell[,]) : Load list =
        if Array2D.length2 grid < 10 then failwith "loads: expected 10 columns (Type..Dir)"
        let cases = [ G; Q; Wd; Wu ]
        [ for i in 0 .. Array2D.length1 grid - 1 do
              let row = i + 1
              let c j = grid.[i, j]
              let values =
                  cases |> List.mapi (fun k lc -> lc, optNum row (LoadCase.name lc) (c (3 + k)))
              let given = values |> List.choose (fun (lc, v) -> v |> Option.map (fun x -> lc, x))
              if given |> List.exists (fun (_, x) -> x <> 0.0) then
                  let trib = optNum row "Trib" (c 1)
                  let kind = text (c 0)
                  if kind = "" then failwithf "row %d: Type is blank (use UDL, PUDL or Point)" row
                  let shape = shapeOf span row kind (optNum row "Start" (c 7)) (optNum row "End" (c 8))
                  let dir = text (c 9)
                  for lc, v in given do
                      let mag = (match trib with Some t -> t * v | None -> v)
                      if mag <> 0.0 then
                          let load: Load =
                              { Case = lc
                                Shape = shape
                                Magnitude = (match shape with Point _ -> Units.kN mag | _ -> mag)
                                Description = text (c 2)
                                Dir = (if LoadCase.isWind lc then dir else "") }
                          yield load ]

    /// Loads table in either layout: a column of cases (G, Q, Wd...) in the first column means the
    /// v0.2 layout (one case per row); load types (UDL, PUDL, Point) mean the v0.3 layout.
    let loads (span: float) (grid: Cell[,]) : Load list =
        let firstCol = [ for i in 0 .. Array2D.length1 grid - 1 -> text grid.[i, 0] ] |> List.filter (fun t -> t <> "")
        if firstCol |> List.exists (fun t -> (LoadCase.tryParse t).IsSome) then loadsByCase span grid
        elif Array2D.length2 grid >= 10 then loadRows span grid
        else loadsByCase span grid

    /// Combinations table. The critical flange is no longer an input (each segment's compression flange
    /// is found from the moment sign); a Crit. flange column in older layouts is read but not used.
    ///   7 columns (v0.3.1): ID | Combination | G | Q | Wd | Wu | Dir
    ///   8 columns (v0.3.0): ID | Crit. flange | Combination | G | Q | Wd | Wu | Dir
    ///   9 / 10 columns (v0.2): ID | Crit. flange | Combination | G | Q | Wd | Wu | Wid | Wiu | [Dir]
    let combinations (grid: Cell[,]) : Combination list =
        // a single cell (e.g. FILTER's "No combinations selected") means no combinations
        if Array2D.length1 grid = 1 && Array2D.length2 grid = 1 then
            []
        else
            let ncol = Array2D.length2 grid
            if ncol < 7 then failwith "combinations: expected 7 columns (ID, description, G, Q, Wd, Wu, Dir)"
            let hasFlange = ncol >= 8
            let first = if hasFlange then 3 else 2
            let caseCols = if ncol <= 8 then [ G; Q; Wd; Wu ] else [ G; Q; Wd; Wu; Wid; Wiu ]
            let dirCol =
                match ncol with
                | 7 -> Some 6
                | 8 -> Some 7
                | n when n >= 10 -> Some 9
                | _ -> None
            [ for i in 0 .. Array2D.length1 grid - 1 do
                  let row = i + 1
                  let c j = grid.[i, j]
                  let id = text (c 0)
                  if id <> "" then
                      let flange =
                          if not hasFlange then Top
                          else
                              (match (text (c 1)).ToUpperInvariant() with
                               | "BOTTOM" -> Bottom
                               | _ -> Top)
                      let factors =
                          caseCols
                          |> List.mapi (fun k lc -> lc, (optNum row (LoadCase.name lc) (c (first + k)) |> Option.defaultValue 0.0))
                          |> List.filter (fun (_, f) -> f <> 0.0)
                      if factors |> List.exists (fun (_, f) -> f < 0.0) then
                          failwithf "combination row %d: factors must be positive (direction comes from the case)" row
                      let combo: Combination =
                          { Id = id
                            Description = text (c (if hasFlange then 2 else 1))
                            CriticalFlange = flange
                            Factors = Map.ofList factors
                            // text only: a blank Dir spilled by FILTER arrives as 0
                            Dir = (match dirCol with
                                   | Some j -> (match c j with Str t -> t.Trim() | _ -> "")
                                   | None -> "")
                            Outside = None
                            Strength = true }
                      yield combo ]

    /// Find one combination by ID
    let combination (id: string) (grid: Cell[,]) =
        let all = combinations grid
        match all |> List.tryFind (fun c -> String.Equals(c.Id, id.Trim(), StringComparison.OrdinalIgnoreCase)) with
        | Some c -> c
        | None -> failwithf "combination '%s' not found (have: %s)" id (String.Join(", ", all |> List.map (fun c -> c.Id)))

    /// Deflection criteria, 5 rows x 2 columns: Span ratio | Max (mm, blank = ratio only)
    let deflectionCriteria (grid: Cell[,]) : DeflectionCriterion list =
        let rows = Array2D.length1 grid
        if (rows <> 5 && rows <> 6) || Array2D.length2 grid < 2 then
            failwith "deflection criteria: expected 5 or 6 rows (6th = wind serviceability) x 2 columns (ratio, max mm)"
        [ for i in 0 .. rows - 1 do
              let ratio =
                  match optNum (i + 1) "ratio" grid.[i, 0] with
                  | Some r when r > 0.0 -> r
                  | _ -> failwithf "deflection criteria row %d: span ratio must be a positive number" (i + 1)
              yield
                  { Ratio = ratio
                    MaxMm = optNum (i + 1) "max" grid.[i, 1] } ]

    /// Restraints table, 5 to 9 columns:
    /// x (mm) | Ref | Description | Top flange | Bottom flange | [αm top] | [αm bottom] | [kl top] | [kl bottom]
    /// αm top / bottom = override for that flange's segment that starts at this row and runs to the next restraint.
    /// Restraint codes F, P, L, U; blank or "–" = no restraint to that flange at this point.
    let restraints (grid: Cell[,]) : RestraintPoint list =
        if Array2D.length2 grid < 5 then failwith "restraints: expected at least 5 columns (x, Ref, Description, Top, Bottom)"
        let code (row: int) (col: string) (c: Cell) =
            match (text c).Trim() with
            | ""
            | "–"
            | "-"
            | "—" -> None
            | t ->
                (match RestraintType.tryParse t with
                 | Some r -> Some r
                 | None -> failwithf "restraint row %d: %s flange code '%s' must be F, P, L, U or –" row col t)
        [ for i in 0 .. Array2D.length1 grid - 1 do
              let row = i + 1
              let xo = optNum row "x" grid.[i, 0]
              if xo.IsSome then
                  let amCol (j: int) name =
                      let v = if Array2D.length2 grid > j then optNum row name grid.[i, j] else None
                      match v with
                      | Some a when a <= 0.0 || a > 2.5 -> failwithf "restraint row %d: %s must be > 0 and <= 2.5" row name
                      | _ -> v
                  let amTop = amCol 5 "αm top"
                  let amBot = amCol 6 "αm bottom"
                  let klCol (j: int) name =
                      let v = if Array2D.length2 grid > j then optNum row name grid.[i, j] else None
                      match v with
                      | Some x when x <= 0.0 || x > 3.0 -> failwithf "restraint row %d: %s must be > 0 and <= 3.0" row name
                      | _ -> v
                  let p: RestraintPoint =
                      { X = xo.Value
                        Ref = text grid.[i, 1]
                        Top = code row "top" grid.[i, 3]
                        Bottom = code row "bottom" grid.[i, 4]
                        AlphaMTop = amTop
                        AlphaMBottom = amBot
                        KlOverrideTop = klCol 7 "kl top"
                        KlOverrideBottom = klCol 8 "kl bottom" }
                  yield p ]

    /// Equally spaced restraints, one row: n | (label) | top code | (label) | bottom code, as on the RFEM tab
    /// (a 3-cell row n | top | bottom also works). n equal segments = n − 1 restraints at L/n, 2L/n, ...
    /// on the flanges given (F, P, L or C; – or blank = none). None when n is blank, 0 or 1.
    let equalSpacing (grid: Cell[,]) : (int * RestraintType option * RestraintType option) option =
        let cols = Array2D.length2 grid
        if Array2D.length1 grid < 1 || cols < 3 then
            None
        else
            let at j = grid.[0, j]
            let topCell, botCell = if cols >= 5 then at 2, at 4 else at 1, at 2
            match optNum 1 "equal segments n" (at 0) with
            | None -> None
            | Some v when v < 1.5 && v > -0.5 -> None
            | Some v ->
                if abs (v - Math.Round v) > 1e-9 || v < 2.0 || v > 100.0 then
                    failwithf "equal segments: n must be a whole number from 2 to 100 (got %g)" v
                let code (name: string) (c: Cell) =
                    match (text c).Trim() with
                    | ""
                    | "–"
                    | "-"
                    | "—" -> None
                    | t ->
                        match RestraintType.tryParse t with
                        | Some RU -> failwithf "equal segments: %s flange code U is only for a free end – use F, P, L or C" name
                        | Some r -> Some r
                        | None -> failwithf "equal segments: %s flange code '%s' must be F, P, L, C or –" name t
                let top, bottom = code "top" topCell, code "bottom" botCell
                if top.IsNone && bottom.IsNone then
                    failwith "equal segments: give a restraint code for the top and/or bottom flange (e.g. L)"
                Some(int (Math.Round v), top, bottom)

    /// The restraints table plus the equally spaced restraints. A table row within 1 mm of a spacing point
    /// takes its place (the table wins), so a brace that differs from the rest can still be entered there.
    let withEqualSpacing (length: float) (spacing: (int * RestraintType option * RestraintType option) option) (pts: RestraintPoint list) =
        match spacing with
        | None -> pts
        | Some(n, top, bottom) ->
            let added =
                [ for i in 1 .. n - 1 do
                      let x = length * float i / float n
                      if not (pts |> List.exists (fun p -> abs (p.X - x) <= 1.0)) then
                          let p: RestraintPoint =
                              { X = x
                                Ref = sprintf "%d/%d L" i n
                                Top = top
                                Bottom = bottom
                                AlphaMTop = None
                                AlphaMBottom = None
                                KlOverrideTop = None
                                KlOverrideBottom = None }
                          yield p ]
            (pts @ added) |> List.sortBy (fun p -> p.X)

    /// OAR > Subdivide on an RFEM tab: the restraints table rewritten with n − 1 equally spaced rows, as a
    /// starting point to edit. `rows`: the table's rows as (x mm from the cell's value, cell formulas B:J).
    /// End rows (x = 0 or L, or Ref "End 1" / "End 2") are always kept; with `replace` every other row goes,
    /// otherwise a new row is only added where no row is within 1 mm. Codes "" = none. Result sorted by x,
    /// blank rows last, padded to the table's row count; fails if the rows don't fit.
    let subdivideTable (length: float) (n: int) (top: string) (bottom: string) (providedBy: string) (replace: bool)
                       (rows: (float option * string[]) list) : string[] list =
        if n < 2 then failwith "n must be 2 or more"
        let width = rows |> List.map (fun (_, cs) -> cs.Length) |> List.fold max 9
        let blank (cs: string[]) = cs |> Array.forall (fun c -> String.IsNullOrWhiteSpace c)
        let isEnd (x: float option, cs: string[]) =
            let r = if cs.Length > 1 then cs.[1].Trim() else ""
            r.Equals("End 1", StringComparison.OrdinalIgnoreCase)
            || r.Equals("End 2", StringComparison.OrdinalIgnoreCase)
            || (match x with
                | Some v -> abs v < 1.0 || abs (v - length) < 1.0
                | None -> false)
        let kept = rows |> List.filter (fun (x, cs) -> not (blank cs) && (not replace || isEnd (x, cs)))
        let added =
            [ for i in 1 .. n - 1 do
                  let x = Math.Round(length * float i / float n)
                  if not (kept |> List.exists (fun (k, _) -> match k with Some v -> abs (v - x) <= 1.0 | None -> false)) then
                      let cs = Array.create width ""
                      cs.[0] <- x.ToString(Globalization.CultureInfo.InvariantCulture)
                      cs.[1] <- sprintf "R%d" i
                      cs.[2] <- providedBy
                      cs.[3] <- top
                      cs.[4] <- bottom
                      yield Some x, cs ]
        let all = (kept @ added) |> List.sortBy (fun (x, _) -> match x with Some v -> v | None -> Double.MaxValue)
        if all.Length > rows.Length then
            failwithf "%d restraint rows needed but the table has %d – use fewer segments, or untick Replace" all.Length rows.Length
        (all |> List.map snd) @ List.init (rows.Length - all.Length) (fun _ -> Array.create width "")

    /// k factors, 2 to 4 rows x 2: kl (load down, load up) | kr (top, bottom) | [continuous Yes/No (top, bottom)] |
    /// [kl for a free (U) tip (load down, load up), default 2.0 / 1.0]
    let kFactors (grid: Cell[,]) : KFactors =
        let rows = Array2D.length1 grid
        if rows < 2 || rows > 4 || Array2D.length2 grid <> 2 then
            failwith "k factors: expected 2 to 4 rows x 2 (kl, kr, [continuous Yes/No], [kl for a free tip]) for top and bottom flanges"
        let v i j name =
            match optNum (i + 1) name grid.[i, j] with
            | Some x when x > 0.0 -> x
            | _ -> failwithf "k factors: %s must be a positive number" name
        let cont j =
            if rows >= 3 then
                (match (text grid.[2, j]).ToUpperInvariant() with
                 | "YES" | "Y" | "TRUE" | "1" -> true
                 | "NO" | "N" | "FALSE" | "0" | "" -> false
                 | t -> failwithf "continuous restraint must be Yes or No (got '%s')" t)
            else false
        { KlDown = v 0 0 "kl load down"
          KlUp = v 0 1 "kl load up"
          KrTop = v 1 0 "kr top"
          KrBottom = v 1 1 "kr bottom"
          ContinuousTop = cont 0
          ContinuousBottom = cont 1
          KlTipDown = (if rows = 4 then v 3 0 "kl free tip, load down" else 2.0)
          KlTipUp = (if rows = 4 then v 3 1 "kl free tip, load up" else 1.0) }

    let yesNo (c: Cell) =
        match (text c).ToUpperInvariant() with
        | "YES"
        | "Y"
        | "TRUE"
        | "1" -> true
        | "NO"
        | "N"
        | "FALSE"
        | "0"
        | "" -> false
        | s -> failwithf "expected Yes or No, got '%s'" s
