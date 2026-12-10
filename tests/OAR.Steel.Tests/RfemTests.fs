module RfemTests

open System
open System.IO
open Expecto
open OAR.Steel
open Helpers

// Benchmarks against the RFEM 6 Steel Design add-on (AS 4100:2020), December 2026.
//   B1: roof beam model, member 3, 530UB82.0 Grade 300, L = 23.035 m, L/L restraints at L/6,
//       kt = kl = kr = 1. RFEM maximum design ratio 0.942 (bottom flange, member moment).
//   B2: member set MS1 (members 1 and 2, member 2 reversed), 250UC72.9 Grade 300, L = 8.0 m, lateral
//       restraint at midspan, 600 kN compression with biaxial bending, second-order (P-Δ) forces.
//       RFEM CO4: Ncy = 1731.92 kN, Ncz = 1940.31 kN (αb = 0.5, from its AS/NZS 3678 plate material),
//       Msy = 295.70 kN.m, Mby = 284.04 kN.m (kl = 1.4), Miy = 181.88 kN.m, η (Cl. 8.4.5) = 0.952.
// Data: rfem_reader.py output, trimmed to the unit being checked (kN, kN.m, m; deflections mm).

let private dataDir =
    let built = Path.Combine(AppContext.BaseDirectory, "Data")
    if Directory.Exists built then built else Path.Combine(__SOURCE_DIRECTORY__, "Data")
let private num (t: string) = Double.Parse(t, Globalization.CultureInfo.InvariantCulture)

let private rows file =
    let lines = File.ReadAllLines(Path.Combine(dataDir, file))
    let h = lines.[0].Split(',')
    let ix name = Array.findIndex ((=) name) h
    ix, lines.[1..] |> Array.map (fun l -> l.Split(','))

let private uls tag : RfemCombo list =
    let ix, rs = rows (sprintf "rfem_%s_forces.csv" tag)
    rs
    |> Array.filter (fun c -> c.[ix "Class"] = "ULS")
    |> Array.groupBy (fun c -> c.[ix "CO"])
    |> Array.map (fun (co, cs) ->
        { Id = co
          Stations =
            cs
            |> Array.map (fun c ->
                { X = num c.[ix "x_m"] * 1000.0
                  N = num c.[ix "N_kN"] * 1e3
                  Vy = num c.[ix "Vy_kN"] * 1e3
                  Vz = num c.[ix "Vz_kN"] * 1e3
                  Mt = num c.[ix "Mt_kNm"] * 1e6
                  My = num c.[ix "My_kNm"] * 1e6
                  Mz = num c.[ix "Mz_kNm"] * 1e6 })
            |> Array.sortBy (fun s -> s.X)
            |> List.ofArray })
    |> List.ofArray

let private sls tag : RfemDeflection list =
    let ix, rs = rows (sprintf "rfem_%s_defl.csv" tag)
    rs
    |> Array.map (fun c ->
        { Combo = c.[ix "CO"]
          X = num c.[ix "x_m"] * 1000.0
          Uz = num c.[ix "uz_rel_mm"]
          Uy = num c.[ix "uy_rel_mm"] })
    |> List.ofArray

let private rp x t b =
    { X = x; Ref = ""; Top = RestraintType.tryParse t; Bottom = RestraintType.tryParse b
      AlphaMTop = None; AlphaMBottom = None; KlOverrideTop = None; KlOverrideBottom = None }

let private k1 =
    { KlDown = 1.0; KlUp = 1.0; KrTop = 1.0; KrBottom = 1.0; ContinuousTop = false; ContinuousBottom = false
      KlTipDown = 2.0; KlTipUp = 1.0 }

let private l1 = 23034.8

let private b1 () =
    let inp =
        { Section = Sections.find "530UB82"; Grade = 300; Length = l1
          Restraints =
            [ rp 0.0 "F" "F"; rp 3839.1 "L" "L"; rp 7678.3 "L" "L"; rp 11517.4 "L" "L"
              rp 15356.5 "L" "L"; rp 19195.6 "L" "L"; rp l1 "F" "F" ]
          K = k1; LeX = Some l1; LeY = Some l1; AlphaB = None; DeflectionRatio = 250.0; DeflectionAbs = None }
    Rfem.design inp (uls "b1") (sls "b1")

let private b2Input =
    { Section = Sections.find "250UC72.9"; Grade = 300; Length = 8000.0
      Restraints = [ rp 0.0 "F" "F"; rp 4000.0 "L" "L"; rp 8000.0 "F" "F" ]
      K = k1; LeX = None; LeY = None; AlphaB = None; DeflectionRatio = 250.0; DeflectionAbs = None }

let private worstSeg flange (r: RfemDesignResult) =
    r.Segments |> List.filter (fun c -> c.Flange = flange) |> List.maxBy (fun c -> c.Utilisation)

[<Tests>]
let tests =
    testList
        "RFEM"
        [ test "αb from Tables 6.3.3(A) and (B): UB / UC 0, channels 0.5 (kf = 1) and 1.0 (kf < 1)" {
              near 1e-9 0.0 (Members.alphaB (Sections.find "250UC72.9") 1.0) "250UC72.9, kf = 1"
              near 1e-9 0.0 (Members.alphaB (Sections.find "530UB82") 0.95) "530UB82, kf < 1"
              near 1e-9 0.5 (Members.alphaB (Sections.find "200PFC") 1.0) "200PFC, kf = 1"
              near 1e-9 1.0 (Members.alphaB (Sections.find "200PFC") 0.95) "200PFC, kf < 1 (other)"
          }

          test "Minor axis φMsy uses Table 5.2 outstand limits λep 9 / λey 25 (HR)" {
              let m = Members.sectionMomentY (Sections.find "250UC72.9") 300
              near 1e-9 25.0 m.Flange.LambdaY "λey"
              Expect.equal m.Class NonCompact "class (λe = 9.47)"
          }

          test "250UC72.9 kf = 1.0 and Cl. 6.3.3 reproduces RFEM's Nc with its αb = 0.5" {
              let s = Sections.find "250UC72.9"
              near 1e-6 1.0 (Members.formFactor s 300) "kf"
              // RFEM's tabulated radii of gyration (111, 64.5 mm) isolate the αc calculation
              within 0.001 1731.92 (Units.toKN (Members.compression s 300 8000.0 111.0 (Some 0.5)).Nc) "Ncy (RFEM major)"
              within 0.001 1940.31 (Units.toKN (Members.compression s 300 4000.0 64.5 (Some 0.5)).Nc) "Ncz (RFEM minor)"
          }

          test "B1 roof beam: member 3 governs at 0.942, bottom flange, CO11 – as RFEM" {
              let r = b1 ()
              within 0.002 558.9 (Units.toKNm r.MomentX.PhiMs) "φMsx"
              let g = worstSeg Bottom r
              Expect.equal g.Combo "CO11" "governing combination"
              near 1.0 11517.4 g.X1 "segment start"
              within 0.002 366.8 (Units.toKNm g.MemberCap.PhiMb) "φMbx"
              near 0.001 0.942 g.Utilisation "utilisation"
              near 0.002 0.731 (worstSeg Top r).Utilisation "top flange (sagging, CO9)"
              near 0.002 0.635 r.Deflection.Value.Utilisation "deflection 58.5 / 92.1"
          }

          test "B2 beam-column with RFEM's settings (αb 0.5, kl 1.4) gives η = 0.952 within 0.5%" {
              let k = { k1 with KlDown = 1.4 }
              let r = Rfem.design { b2Input with AlphaB = Some 0.5; K = k } (uls "b2") (sls "b2")
              within 0.002 266.1 (Units.toKNm r.MomentX.PhiMs) "φMsx (0.9 × 295.70)"
              within 0.002 (0.9 * 284.04) (Units.toKNm (worstSeg Top r).MemberCap.PhiMb) "φMbx (Le 5.6 m)"
              let c = r.Combined |> List.filter (fun c -> c.Combo = "CO4") |> List.maxBy (fun c -> c.Biaxial)
              near 1.0 4000.0 c.X "location"
              within 0.005 0.952 c.Biaxial "η Cl. 8.4.5 (CO4)"
              within 0.005 (0.9 * 181.88) (Units.toKNm c.PhiMix) "φMix"
          }

          test "B2 with AS 4100 αb = 0 for a hot-rolled UC: in-plane governs at 0.891" {
              let r = Rfem.design b2Input (uls "b2") (sls "b2")
              near 1e-9 0.0 r.CompressionX.AlphaB "αb"
              let c = r.Combined |> List.maxBy (fun c -> c.Utilisation)
              near 0.002 0.891 c.Utilisation "worst combined"
              Expect.equal c.Basis "Cl. 8.4.2 in-plane" "governing clause"
              near 0.002 0.808 r.Deflection.Value.Utilisation "deflection 25.9 / 32.0"
          }

          test "member set stitched across reversed member 2: moments continuous at the joint" {
              let co4 = uls "b2" |> List.find (fun c -> c.Id = "CO4")
              let at x = co4.Stations |> List.filter (fun s -> abs (s.X - x) < 1.0)
              let mys = at 4000.0 |> List.map (fun s -> s.My)
              Expect.isTrue (mys |> List.forall (fun m -> abs (m - mys.Head) < 1.0)) "My equal both sides of the joint"
              let mzs = at 4000.0 |> List.map (fun s -> s.Mz)
              Expect.isTrue (mzs |> List.forall (fun m -> abs (m - mzs.Head) < 1.0)) "Mz equal both sides (sign flipped on member 2)"
          } 
          test "import: station rows only, extremes and totals dropped" {
              let row m x d l n = { MemberNo = m; Location = x; Description = d; Label = l; Specification = ""; N = n; Vy = 0.0; Vz = 0.0; Mt = 0.0; My = 0.0; Mz = 0.0 }
              let rows = [ row 1 (Some 0.0) "1" "" 1.0; row 1 (Some 2.0) "1" "" 2.0; row 1 (Some 1.0) "Extremes" "N" 9.0; row 1 None "Total" "" 9.0 ]
              let st = RfemImport.stations rows
              Expect.equal (st.[1] |> List.map (fun r -> r.N)) [ 1.0; 2.0 ] "station rows"
          }

          test "import: member set chained from its free end with fewest reversals" {
              // members listed out of order; member 2 runs backwards (node 3 -> 2)
              let nodes = Map.ofList [ 1, (1, 2); 2, (3, 2); 3, (3, 4) ]
              let ordered, warn = RfemImport.chain [ 3; 1; 2 ] nodes
              Expect.isTrue warn.IsNone "no warning"
              Expect.equal ordered [ 1, false; 2, true; 3, false ] "order and reversal"
          }

          test "import: reversed member flips x, Vz and Mz but not My" {
              let row x vz my mz = { MemberNo = 2; Location = Some x; Description = "2"; Label = ""; Specification = ""; N = 0.0; Vy = 0.0; Vz = vz; Mt = 0.0; My = my; Mz = mz }
              let st = Map.ofList [ 2, [ row 0.0 -1000.0 0.0 0.0; row 4.0 1000.0 5000.0 2000.0 ] ]
              let out = RfemImport.stitch [ 2, true ] st (Map.ofList [ 2, 4.0 ])
              let x0, _, _, vz0, _, my0, mz0 = out.Head
              near 1e-9 0.0 x0 "x of the first station (member end 2)"
              near 1e-9 -1.0 vz0 "Vz flipped (kN)"
              near 1e-9 5.0 my0 "My kept (kN.m)"
              near 1e-9 -2.0 mz0 "Mz flipped (kN.m)"
          }

          test "import: classification, specification, section and grade names" {
              Expect.equal (RfemImport.classify "SLS - Serviceability" "DESIGN_SITUATION_TYPE_SLS_SERVICEABILITY_NZS") "SLS" "SLS"
              Expect.equal (RfemImport.classify "ULS - Strength" "DESIGN_SITUATION_TYPE_ULS_STRENGTH_AS_NZS") "ULS" "ULS"
              let t, s, g, l = RfemImport.parseSpecification "Beam | 13 - UC 250x250x72.9 | 7 - 300 (AS/NZS 3678) | L : 4.000 m"
              Expect.equal (t, s, g) ("Beam", "UC 250x250x72.9", "300 (AS/NZS 3678)") "parts"
              near 1e-9 4.0 l.Value "length"
              Expect.equal (RfemImport.gradeNumber "300 (AS/NZS 3678)") (Some 300) "grade"
              match RfemImport.sectionDesignation "UB 530x209x82" with
              | Ok sec -> Expect.equal sec.Designation "530UB82" "UB"
              | Error e -> failtestf "%s" e
              match RfemImport.sectionDesignation "UC 250x250x72.9" with
              | Ok sec -> Expect.equal sec.Designation "250UC72.9" "UC"
              | Error e -> failtestf "%s" e
          }

          test "import: deflection relative to the line between the unit ends (mm)" {
              let row x uz = { MemberNo = 1; Location = Some x; Description = "1"; Label = ""; Uy = 0.0; Uz = uz }
              let st = Map.ofList [ 1, [ row 0.0 0.002; row 2.0 0.010; row 4.0 0.004 ] ]
              let pts = RfemImport.stitchDeflections [ 1, false ] st (Map.ofList [ 1, 4.0 ])
              let _, mid, _ = pts.[1]
              near 1e-9 7.0 mid "10 - (2 + 4)/2"
          }

          test "equal segments: the row n | top | bottom, blank n = none, bad codes reported" {
              let row (cells: Cell list) = Array2D.init 1 cells.Length (fun _ j -> cells.[j])
              let full n t b = row [ n; Str "top"; t; Str "bottom"; b ]
              Expect.equal (Inputs.equalSpacing (full (Num 6.0) (Str "L") (Str "L"))) (Some(6, Some RL, Some RL)) "6, L / L"
              Expect.equal (Inputs.equalSpacing (full Blank (Str "L") (Str "L"))) None "blank n"
              Expect.equal (Inputs.equalSpacing (full (Num 1.0) (Str "L") (Str "L"))) None "n = 1: no restraints"
              Expect.equal (Inputs.equalSpacing (row [ Num 4.0; Str "–"; Str "F" ])) (Some(4, None, Some RF)) "3-cell row, bottom only"
              Expect.throws (fun () -> Inputs.equalSpacing (full (Num 2.5) (Str "L") (Str "L")) |> ignore) "n not whole"
              Expect.throws (fun () -> Inputs.equalSpacing (full (Num 6.0) (Str "U") (Str "L")) |> ignore) "U not allowed"
              Expect.throws (fun () -> Inputs.equalSpacing (full (Num 6.0) Blank Blank) |> ignore) "no flange given"
          }

          test "equal segments: n − 1 restraints at L/n, a table row at the same x wins" {
              let table = [ rp 0.0 "F" "F"; rp 11517.4 "F" "F"; rp l1 "F" "F" ]
              let pts = Inputs.withEqualSpacing l1 (Some(6, Some RL, Some RL)) table
              Expect.equal pts.Length 7 "2 ends + 5 braces (the one at L/2 from the table)"
              let xs = pts |> List.map (fun p -> p.X)
              Expect.isTrue (xs = List.sort xs) "sorted by x"
              near 0.1 (l1 / 6.0) xs.[1] "first brace at L/6"
              Expect.equal (pts |> List.find (fun p -> abs (p.X - 11517.4) < 1.0)).Top (Some RF) "table row kept at L/2"
              Expect.equal (Inputs.withEqualSpacing l1 None table) table "no spacing: table unchanged"
          }

          test "B1 with 6 equal segments instead of the table gives RFEM's 0.942" {
              let pts = Inputs.withEqualSpacing l1 (Some(6, Some RL, Some RL)) [ rp 0.0 "F" "F"; rp l1 "F" "F" ]
              let inp =
                  { Section = Sections.find "530UB82"; Grade = 300; Length = l1; Restraints = pts
                    K = k1; LeX = Some l1; LeY = Some l1; AlphaB = None; DeflectionRatio = 250.0; DeflectionAbs = None }
              let r = Rfem.design inp (uls "b1") (sls "b1")
              near 0.001 0.942 (worstSeg Bottom r).Utilisation "bottom flange utilisation"
          }

          test "View graphics for an RFEM unit: list, picture with φMb lines, readout" {
              let r = b1 ()
              let pts = [ rp 0.0 "F" "F"; rp 3839.1 "L" "L"; rp 7678.3 "L" "L"; rp 11517.4 "L" "L"; rp 15356.5 "L" "L"; rp 19195.6 "L" "L"; rp l1 "F" "F" ]
              let ulsCombos = uls "b1"
              let d: RfemGraphicsData =
                  { Title = "B1 · M3 · 530UB82"
                    Length = l1
                    Restraints = pts
                    ContinuousTop = false
                    ContinuousBottom = false
                    Uls = ulsCombos
                    Sls = []
                    Deflections = sls "b1"
                    Segments = r.Segments
                    ComboNames = Map.ofList [ "CO11", "1.2G + 1.5Q" ] }
              let src = Graphics.ofRfem d
              Expect.isFalse src.HasLoads "no loads on an RFEM tab"
              let items = src.Items
              Expect.equal items.Head.Id "Envelope" "envelope first"
              Expect.equal (items |> List.filter (fun i -> i.Group = "ULS combinations") |> List.length) (ulsCombos.Length + 1) "every ULS combination"
              let co11 = items |> List.find (fun i -> i.Id = "CO11")
              Expect.stringContains co11.Description "1.2G + 1.5Q" "combination name"
              let all = { Loads = true; Reactions = true; Shear = true; Moment = true; Deflection = true; Restraints = true; Limit = true; Capacity = true }
              let case = src.Solve co11
              let scene = case.Draw all 1100.0 800.0
              let texts = scene.Prims |> List.choose (function PText(_, _, t, _, _, _, _) -> Some t | _ -> None)
              Expect.isTrue (texts |> List.exists (fun t -> t.StartsWith "φMb 367 ·" || t.StartsWith "φMb bot. = 367")) "bottom flange φMb line, as the sheet"
              Expect.isTrue (texts |> List.exists (fun t -> t = "Flange restraints")) "restraints strip"
              Expect.isTrue (texts |> List.exists (fun t -> t = "3,839")) "segment dimension"
              Expect.stringContains (case.Readout 11517.4) "My = " "readout"
              let env = src.Solve items.Head
              Expect.isNonEmpty (env.Draw all 1100.0 800.0).Prims "envelope picture"
              // φMb lines joined into a stepped envelope: dashed red verticals at the unit ends and the steps
              let verticals =
                  scene.Prims
                  |> List.choose (function
                      | PLine(xa, ya, xb, yb, "#C0392B", _, true) when abs (xa - xb) < 1e-9 && abs (ya - yb) > 0.5 -> Some xa
                      | _ -> None)
              Expect.isTrue (verticals |> List.exists (fun x -> abs (x - scene.X0) < 1e-6)) "vertical at end 1"
              Expect.isTrue (verticals |> List.exists (fun x -> abs (x - scene.X1) < 1e-6)) "vertical at end 2"
              // envelope: each segment's φMb is its governing combination's (named), drawn with that combination's own curve
              let envScene = env.Draw all 1100.0 800.0
              let envTexts = envScene.Prims |> List.choose (function PText(_, _, t, _, _, _, _) -> Some t | _ -> None)
              Expect.isTrue (envTexts |> List.exists (fun t -> t.StartsWith "CO11 · φMb")) "governing combination named on its φMb line"
              Expect.isTrue (envScene.Prims |> List.exists (function PPolyline(_, "#1F2B26", _) -> true | _ -> false)) "governing curve drawn"
              let worst = r.Segments |> List.filter (fun c -> c.Flange = Bottom && c.X1 <= 13000.0 && 13000.0 <= c.X2) |> List.maxBy (fun c -> c.Utilisation)
              Expect.stringContains (env.Readout 13000.0) (sprintf "bot.: %s · φMb" worst.Combo) "readout names the governing combination"
              Expect.stringContains (case.Readout 13000.0) "bot.: φMb" "single combination: its own φMb"
          }

          test "Subdivide: table filled with n − 1 rows at L/n, ends kept, sorted, padded" {
              let row (x: float option) (cells: string list) = x, (cells @ List.replicate (9 - cells.Length) "" |> List.toArray)
              let empty = List.init 38 (fun _ -> row None [])
              let table =
                  [ row (Some 0.0) [ "0"; "End 1"; "RFEM node (end 1)"; "F"; "F" ]
                    row (Some 23035.0) [ "=IFERROR(ROUND(H33*1000,0),\"\")"; "End 2"; "RFEM node (end 2)"; "F"; "F" ] ]
              let rows = table @ [ row (Some 9214.0) [ "9214"; ""; "Purlin"; "L"; "L" ] ] @ empty.Tail
              let out = Inputs.subdivideTable 23035.0 6 "L" "L" "Fly brace" true rows
              Expect.equal out.Length 40 "padded to the table"
              let used = out |> List.filter (fun cs -> cs.[0] <> "")
              Expect.equal (used |> List.map (fun cs -> cs.[0])) [ "0"; "3839"; "7678"; "11518"; "15357"; "19196"; "=IFERROR(ROUND(H33*1000,0),\"\")" ] "x in order, End 2 formula kept last"
              Expect.equal used.[1] [| "3839"; "R1"; "Fly brace"; "L"; "L"; ""; ""; ""; "" |] "new row"
              // keep existing rows: the purlin at 9214 stays, braces added around it, none duplicated
              let kept = Inputs.subdivideTable 23035.0 5 "" "L" "Fly brace" false rows |> List.filter (fun cs -> cs.[0] <> "")
              Expect.equal (kept |> List.map (fun cs -> cs.[0])) [ "0"; "4607"; "9214"; "13821"; "18428"; "=IFERROR(ROUND(H33*1000,0),\"\")" ] "purlin row kept at 2/5 L"
              Expect.equal (kept |> List.find (fun cs -> cs.[0] = "9214")).[2] "Purlin" "existing row unchanged"
              Expect.equal (kept |> List.find (fun cs -> cs.[0] = "4607")).[3] "" "top flange none"
              Expect.throws (fun () -> Inputs.subdivideTable 23035.0 41 "L" "L" "" true rows |> ignore) "more rows than the table"
          } ]

