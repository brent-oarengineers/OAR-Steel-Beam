namespace OAR.Steel

open System
open System.Globalization

/// Raw RFEM WebService rows and model objects, already converted from the Dlubal client types by the add-in.
/// RFEM units: N, N.m, m (forces / moments / locations), m (deformations).
type RfemRawForce =
    { MemberNo: int
      /// x along the member, m (None on summary rows)
      Location: float option
      /// "Extremes", "Total", ... on summary rows; the member number on station rows
      Description: string
      /// set on the extreme-value rows ("N", "My", ...), blank on station rows
      Label: string
      /// "Beam | 13 - UC 200x200x52.2 | 7 - 300 (AS/NZS 3678) | L : 0.400 m" (first station row of a member)
      Specification: string
      N: float
      Vy: float
      Vz: float
      Mt: float
      My: float
      Mz: float }

type RfemRawDeflection =
    { MemberNo: int
      Location: float option
      Description: string
      Label: string
      Uy: float
      Uz: float }

type RfemModelMember =
    { No: int
      NodeStart: int option
      NodeEnd: int option
      /// m
      Length: float option }

type RfemModelSet =
    { No: int
      Name: string
      Members: int list
      Continuous: bool }

type RfemComboInfo =
    { No: int
      Name: string
      DesignSituation: int option
      DsName: string
      DsType: string
      /// "ULS", "SLS" or "?"
      Class: string }

/// One design unit: a member set, or a member that is in no set
type RfemUnit =
    { Id: string
      Kind: string
      /// members in order along the unit, with true where the member runs backwards
      Ordered: (int * bool) list
      Name: string
      Section: string
      Grade: string
      MemberType: string
      /// m
      Length: float }

/// Everything the RFEM tabs need, in the units the RFEM Data sheet stores (kN, kN.m, m; deflection mm)
type RfemImportResult =
    { Model: string
      Units: RfemUnit list
      Combos: RfemComboInfo list
      /// unit, CO id, class, x unit m, N, Vy, Vz, Mt, My, Mz
      Forces: (string * string * string * float * float * float * float * float * float * float) list
      /// unit, CO id, x unit m, uz rel mm, uy rel mm
      Deflections: (string * string * float * float * float) list
      Log: string list }

module RfemImport =

    let private summaryDescriptions =
        set [ "Extremes"; "Total"; "Total max"; "Total min"; "Total max/min values with corresponding values" ]

    let private isStation (label: string) (description: string) (location: float option) =
        String.IsNullOrWhiteSpace label
        && not (summaryDescriptions.Contains(if isNull description then "" else description.Trim()))
        && location.IsSome

    /// Station rows only (extremes and totals dropped), per member, sorted by x; duplicates at nodes kept in order.
    let stations (rows: RfemRawForce list) : Map<int, RfemRawForce list> =
        rows
        |> List.filter (fun r -> isStation r.Label r.Description r.Location)
        |> List.groupBy (fun r -> r.MemberNo)
        |> List.map (fun (m, rs) -> m, rs |> List.sortBy (fun r -> r.Location.Value))
        |> Map.ofList

    let deflectionStations (rows: RfemRawDeflection list) : Map<int, RfemRawDeflection list> =
        rows
        |> List.filter (fun r -> isStation r.Label r.Description r.Location)
        |> List.groupBy (fun r -> r.MemberNo)
        |> List.map (fun (m, rs) -> m, rs |> List.sortBy (fun r -> r.Location.Value))
        |> Map.ofList

    /// "Beam | 13 - UC 200x200x52.2 | 7 - 300 (AS/NZS 3678) | L : 0.400 m" -> (type, section, grade, length m)
    let parseSpecification (spec: string) =
        if String.IsNullOrWhiteSpace spec then
            "", "", "", None
        else
            let parts = spec.Split('|') |> Array.map (fun p -> p.Trim())
            let stripNo (s: string) =
                let i = s.IndexOf(" - ")
                if i >= 0 then s.Substring(i + 3).Trim() else s
            let part i = if parts.Length > i then parts.[i] else ""
            let len =
                let p = part 3
                let i = p.IndexOf(':')
                if i < 0 then None
                else
                    match Double.TryParse(p.Substring(i + 1).Replace("m", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture) with
                    | true, v -> Some v
                    | _ -> None
            part 0, stripNo (part 1), stripNo (part 2), len

    /// Order a set's members end to end through their shared nodes, from the free end that leaves the
    /// fewest members reversed. Falls back to RFEM's listed order (with a warning) when nodes are missing
    /// or the set is not a simple chain.
    let chain (listed: int list) (nodes: Map<int, int * int>) : (int * bool) list * string option =
        let asListed = listed |> List.map (fun m -> m, false)
        if List.length listed <= 1 then asListed, None
        elif listed |> List.exists (fun m -> not (nodes.ContainsKey m)) then
            asListed, Some "node data missing – RFEM's listed order used, no reversal check"
        else
            let ends = listed |> List.collect (fun m -> let a, b = nodes.[m] in [ a; b ])
            let count = ends |> List.countBy id |> Map.ofList
            let free = count |> Map.filter (fun _ c -> c = 1) |> Map.toList |> List.map fst
            if free.Length <> 2 || (count |> Map.exists (fun _ c -> c > 2)) then
                asListed, Some "set is not a simple chain – RFEM's listed order used"
            else
                let walk start =
                    let rec go cur used acc =
                        if List.length acc = List.length listed then Some(List.rev acc)
                        else
                            match listed |> List.tryFind (fun m -> not (Set.contains m used) && (let a, b = nodes.[m] in a = cur || b = cur)) with
                            | None -> None
                            | Some m ->
                                let a, b = nodes.[m]
                                let rev = a <> cur
                                go (if rev then a else b) (Set.add m used) ((m, rev) :: acc)
                    go start Set.empty []
                match [ walk free.[0]; walk free.[1] ] |> List.choose id with
                | [] -> asListed, Some "chain broken – RFEM's listed order used"
                | opts -> (opts |> List.minBy (fun o -> o |> List.filter snd |> List.length)), None

    /// Stations of one unit in kN / kN.m with x along the unit (m). A reversed member is flipped:
    /// x runs backwards and Vz and Mz change sign (reversing local x flips local y; My, N, Vy, Mt keep their sign).
    let stitch (ordered: (int * bool) list) (sts: Map<int, RfemRawForce list>) (lengths: Map<int, float>) =
        let mutable offset = 0.0
        [ for m, rev in ordered do
              let rs = defaultArg (sts.TryFind m) []
              let l =
                  match lengths.TryFind m with
                  | Some v -> v
                  | None -> rs |> List.fold (fun a r -> max a r.Location.Value) 0.0
              for r in (if rev then List.rev rs else rs) do
                  let xm = r.Location.Value
                  let xu = offset + (if rev then l - xm else xm)
                  let s v = if rev then -v else v
                  yield Math.Round(xu, 4), r.N / 1e3, r.Vy / 1e3, s r.Vz / 1e3, r.Mt / 1e3, r.My / 1e3, s r.Mz / 1e3
              offset <- offset + l ]

    /// Deflections of one unit (mm) and relative to the straight line between the unit ends
    let stitchDeflections (ordered: (int * bool) list) (sts: Map<int, RfemRawDeflection list>) (lengths: Map<int, float>) =
        let mutable offset = 0.0
        let pts =
            [ for m, rev in ordered do
                  let rs = defaultArg (sts.TryFind m) []
                  let l =
                      match lengths.TryFind m with
                      | Some v -> v
                      | None -> rs |> List.fold (fun a r -> max a r.Location.Value) 0.0
                  for r in (if rev then List.rev rs else rs) do
                      let xm = r.Location.Value
                      yield Math.Round(offset + (if rev then l - xm else xm), 4), r.Uz * 1000.0, (if rev then -r.Uy else r.Uy) * 1000.0
                  offset <- offset + l ]
        match pts with
        | [] -> []
        | _ ->
            let x0, uz0, uy0 = pts.Head
            let x1, uz1, uy1 = List.last pts
            let line a b x = if x1 > x0 then a + (b - a) * (x - x0) / (x1 - x0) else a
            pts |> List.map (fun (x, uz, uy) -> x, uz - line uz0 uz1 x, uy - line uy0 uy1 x)

    /// ULS / SLS from the design situation (name or type), else the combination name
    let classify (name: string) (dsType: string) =
        let t = ((if isNull dsType then "" else dsType) + " " + (if isNull name then "" else name)).ToUpperInvariant()
        if t.Contains "SLS" || t.Contains "SERVICEAB" then "SLS"
        elif t.Contains "ULS" || t.Contains "STR" || t.Contains "STRENGTH" || t.Contains "ULTIMATE" then "ULS"
        else "?"

    /// Design units: every member set, then every member in no set
    let units (members: RfemModelMember list) (sets: RfemModelSet list) (log: ResizeArray<string>) =
        let nodes =
            members
            |> List.choose (fun m ->
                match m.NodeStart, m.NodeEnd with
                | Some a, Some b -> Some(m.No, (a, b))
                | _ -> None)
            |> Map.ofList
        let inSet = sets |> List.collect (fun s -> s.Members) |> Set.ofList
        [ for s in sets do
              if not s.Members.IsEmpty then
                  let ordered, warn = chain s.Members nodes
                  warn |> Option.iter (fun w -> log.Add(sprintf "Member set %d: %s" s.No w))
                  let rev = ordered |> List.filter snd |> List.map fst
                  if not rev.IsEmpty then
                      log.Add(sprintf "Member set %d: members %A run backwards – x flipped, Vz and Mz sign changed" s.No rev)
                  if not s.Continuous then log.Add(sprintf "Member set %d is not a continuous set" s.No)
                  yield { Id = sprintf "MS%d" s.No; Kind = "Member set"; Ordered = ordered; Name = s.Name
                          Section = ""; Grade = ""; MemberType = ""; Length = 0.0 }
          for m in members do
              if not (inSet.Contains m.No) then
                  yield { Id = sprintf "M%d" m.No; Kind = "Member"; Ordered = [ m.No, false ]; Name = ""
                          Section = ""; Grade = ""; MemberType = ""; Length = 0.0 } ]

    /// Fill a unit's section, grade, type and length from the members' specifications and lengths
    let describe (u: RfemUnit) (specs: Map<int, string>) (lengths: Map<int, float>) (log: ResizeArray<string>) =
        let parts = u.Ordered |> List.map (fun (m, _) -> m, parseSpecification (defaultArg (specs.TryFind m) ""))
        let distinctOf f = parts |> List.map (snd >> f) |> List.filter (fun s -> s <> "") |> List.distinct
        let secs = distinctOf (fun (_, s, _, _) -> s)
        if secs.Length > 1 then log.Add(sprintf "%s: mixed sections %A" u.Id secs)
        let len =
            parts
            |> List.sumBy (fun (m, (_, _, _, l)) ->
                match lengths.TryFind m with
                | Some v -> v
                | None -> defaultArg l 0.0)
        { u with
            Section = String.Join(" / ", secs)
            Grade = String.Join(" / ", distinctOf (fun (_, _, g, _) -> g))
            MemberType = String.Join(" / ", distinctOf (fun (t, _, _, _) -> t))
            Length = Math.Round(len, 4) }

    // ---------- RFEM Data sheet layout (written by the add-in, read by the worksheet functions) ----------

    let unitsHeader = [ "Unit"; "Type"; "Members ((r) = reversed)"; "Section"; "Grade"; "Member type"; "L (m)"; "Set name" ]
    let combosHeader = [ "CO"; "Name"; "DS"; "Design situation"; "Class" ]
    let forcesHeader = [ "Unit"; "CO"; "Class"; "x (m)"; "N (kN)"; "Vy (kN)"; "Vz (kN)"; "Mt (kN.m)"; "My (kN.m)"; "Mz (kN.m)" ]
    let deflHeader = [ "Unit"; "CO"; "x (m)"; "uz rel (mm)"; "uy rel (mm)" ]

    let unitRows (r: RfemImportResult) : obj list list =
        [ for u in r.Units ->
              [ box u.Id; box u.Kind
                box (String.Join(", ", u.Ordered |> List.map (fun (m, rv) -> sprintf "%d%s" m (if rv then "(r)" else ""))))
                box u.Section; box u.Grade; box u.MemberType; box u.Length; box u.Name ] ]

    let comboRows (r: RfemImportResult) : obj list list =
        [ for c in r.Combos ->
              [ box (sprintf "CO%d" c.No); box c.Name
                (match c.DesignSituation with Some d -> box (float d) | None -> box "")
                box c.DsName; box c.Class ] ]

    let forceRows (r: RfemImportResult) : obj list list =
        [ for (u, co, cls, x, n, vy, vz, mt, my, mz) in r.Forces ->
              [ box u; box co; box cls; box x; box n; box vy; box vz; box mt; box my; box mz ] ]

    let deflRows (r: RfemImportResult) : obj list list =
        [ for (u, co, x, uz, uy) in r.Deflections -> [ box u; box co; box x; box uz; box uy ] ]

    // ---------- reading the RFEM Data sheet back ----------

    let private cellText (c: Cell) =
        match c with
        | Str s -> s.Trim()
        | Num v -> v.ToString(CultureInfo.InvariantCulture)
        | Blank -> ""

    let private cellNum (c: Cell) =
        match c with
        | Num v -> v
        | Str s ->
            match Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture) with
            | true, v -> v
            | _ -> 0.0
        | Blank -> 0.0

    /// Rows of a data table whose first column matches the unit (header row, if any, is skipped by the match)
    let private rowsFor (unit: string) (grid: Cell[,]) =
        [ for i in 0 .. Array2D.length1 grid - 1 do
              if String.Equals(cellText grid.[i, 0], unit, StringComparison.OrdinalIgnoreCase) then
                  yield [ for j in 0 .. Array2D.length2 grid - 1 -> grid.[i, j] ] ]

    /// Unit description from the units table: section, grade, member type, length (m)
    let readUnit (unit: string) (unitsGrid: Cell[,]) =
        match rowsFor unit unitsGrid with
        | [] -> failwithf "design unit '%s' is not in the RFEM import (OAR > Import from RFEM)" unit
        | r :: _ ->
            let at i = if r.Length > i then r.[i] else Blank
            {| Members = cellText (at 2); Section = cellText (at 3); Grade = cellText (at 4); MemberType = cellText (at 5)
               Length = cellNum (at 6) |}

    /// Combinations of one unit of one class ("ULS" or "SLS") as engine input (N, N.mm, mm)
    let readClass (cls: string) (unit: string) (forcesGrid: Cell[,]) : RfemCombo list =
        rowsFor unit forcesGrid
        |> List.filter (fun r -> cellText r.[2] = cls)
        |> List.groupBy (fun r -> cellText r.[1])
        |> List.map (fun (co, rs) ->
            { Id = co
              Stations =
                rs
                |> List.map (fun r ->
                    { X = cellNum r.[3] * 1000.0; N = cellNum r.[4] * 1e3; Vy = cellNum r.[5] * 1e3; Vz = cellNum r.[6] * 1e3
                      Mt = cellNum r.[7] * 1e6; My = cellNum r.[8] * 1e6; Mz = cellNum r.[9] * 1e6 })
                |> List.sortBy (fun s -> s.X) })

    /// ULS combinations of one unit as engine input (N, N.mm, mm)
    let readUls (unit: string) (forcesGrid: Cell[,]) = readClass "ULS" unit forcesGrid

    /// CO id -> combination name, from the combinations table (CO | Name | ...)
    let comboNames (combosGrid: Cell[,]) : Map<string, string> =
        [ for i in 0 .. Array2D.length1 combosGrid - 1 do
              if Array2D.length2 combosGrid >= 2 then
                  let id = cellText combosGrid.[i, 0]
                  if id.StartsWith("CO", StringComparison.OrdinalIgnoreCase) then yield id, cellText combosGrid.[i, 1] ]
        |> Map.ofList

    let readDeflections (unit: string) (deflGrid: Cell[,]) : RfemDeflection list =
        rowsFor unit deflGrid
        |> List.map (fun r -> { Combo = cellText r.[1]; X = cellNum r.[2] * 1000.0; Uz = cellNum r.[3]; Uy = cellNum r.[4] })

    /// RFEM section name -> OAR section designation, e.g. "UB 530x209x82" -> "530UB82", "UC 250x250x72.9" -> "250UC72.9",
    /// "PFC 200x75x23" -> "200PFC", "SHS 100x100x5" / "RHS 150x100x5" -> "100x100x5 SHS" / "150x100x5 RHS".
    /// Tries the OAR library and returns the first designation that exists.
    let sectionDesignation (rfemName: string) : Result<Section, string> =
        let raw = if isNull rfemName then "" else rfemName.Trim()
        let toks = raw.Split([| ' ' |], StringSplitOptions.RemoveEmptyEntries)
        let candidates =
            if toks.Length >= 2 then
                let fam = toks.[0].ToUpperInvariant()
                let dims = toks.[1].Split('x')
                let tidy (s: string) = (match Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture) with
                                        | true, v -> v.ToString("0.###", CultureInfo.InvariantCulture)
                                        | _ -> s)
                match fam with
                | "UB" | "UC" | "WB" | "WC" when dims.Length >= 3 ->
                    [ sprintf "%s%s%s" dims.[0] fam (tidy dims.[2]); sprintf "%s%s%s" dims.[0] fam dims.[2] ]
                | "PFC" when dims.Length >= 1 -> [ sprintf "%sPFC" dims.[0] ]
                | "SHS" | "RHS" -> [ sprintf "%s %s" toks.[1] fam; sprintf "%s%s" toks.[1] fam ]
                | _ -> []
            else []
        match (raw :: candidates) |> List.tryPick (fun c -> match Sections.tryFind c with Ok s -> Some s | Error _ -> None) with
        | Some s -> Ok s
        | None -> Error(sprintf "RFEM section '%s' is not in the OAR section library – enter the designation on the tab" raw)

    /// "300 (AS/NZS 3678)" -> 300
    let gradeNumber (rfemGrade: string) =
        let digits = (if isNull rfemGrade then "" else rfemGrade) |> Seq.takeWhile Char.IsDigit |> Seq.toArray |> String
        match Int32.TryParse digits with
        | true, g -> Some g
        | _ -> None
