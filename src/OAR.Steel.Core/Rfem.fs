namespace OAR.Steel

open System

/// One RFEM result station along a design unit (member or member set), as written by rfem_reader.py.
/// Units here: x in mm, forces in N, moments in N.mm. RFEM local axes: My major (sagging +), Mz minor,
/// N tension +.
type RfemStation =
    { X: float
      N: float
      Vy: float
      Vz: float
      Mt: float
      My: float
      Mz: float }

/// All stations of one combination for one design unit, sorted by x (duplicates at nodes kept).
type RfemCombo =
    { Id: string
      Stations: RfemStation list }

/// SLS deflection station: local deflection relative to the line between the unit ends (mm)
type RfemDeflection =
    { Combo: string
      X: float
      Uz: float
      Uy: float }

/// Design inputs for one RFEM design unit (one calc tab)
type RfemDesignInput =
    { Section: Section
      Grade: int
      /// unit length, mm
      Length: float
      Restraints: RestraintPoint list
      K: KFactors
      /// compression effective lengths (mm); None = L (major) and the largest restraint spacing (minor)
      LeX: float option
      LeY: float option
      AlphaB: float option
      /// deflection limit L / n, and optional absolute limit (mm)
      DeflectionRatio: float
      DeflectionAbs: float option }

type RfemShearCheck =
    { Combo: string
      X: float
      VStar: float
      PhiVv: float
      Utilisation: float }

type RfemDeflectionCheck =
    { Combo: string
      X: float
      Delta: float
      Limit: float
      Utilisation: float }

type RfemDesignResult =
    { MomentX: SectionMoment
      MomentY: SectionMoment option
      CompressionX: CompressionCapacity
      CompressionY: CompressionCapacity
      Shear: ShearCapacity
      Segments: SegmentCheck list
      Combined: CombinedCheck list
      ShearChecks: RfemShearCheck list
      Deflection: RfemDeflectionCheck option
      Warnings: string list }

module Rfem =

    /// Linear interpolation of a station quantity at x. At a duplicated x (left / right of a node) the
    /// value with the larger magnitude is returned.
    let valueAt (f: RfemStation -> float) (sts: RfemStation list) (x: float) =
        match sts with
        | [] -> 0.0
        | _ ->
            let arr = List.toArray sts
            let at = arr |> Array.filter (fun s -> abs (s.X - x) <= 1e-6)
            if at.Length > 0 then
                at |> Array.map f |> Array.maxBy abs
            elif x <= arr.[0].X then f arr.[0]
            elif x >= arr.[arr.Length - 1].X then f arr.[arr.Length - 1]
            else
                let i = arr |> Array.findIndex (fun s -> s.X > x)
                let a, b = arr.[i - 1], arr.[i]
                f a + (f b - f a) * (x - a.X) / (b.X - a.X)

    /// Largest value of g(f(station)) over [x1, x2], including interpolated end values: (x, f value)
    let maxOn (f: RfemStation -> float) (g: float -> float) (sts: RfemStation list) (x1: float) (x2: float) =
        let inside = sts |> List.filter (fun s -> s.X >= x1 - 1e-6 && s.X <= x2 + 1e-6) |> List.map (fun s -> s.X, f s)
        let ends = [ x1, valueAt f sts x1; x2, valueAt f sts x2 ]
        (inside @ ends) |> List.maxBy (fun (_, v) -> g v)

    let private compressive (flange: Flange) (m: float) =
        match flange with
        | Top -> max 0.0 m
        | Bottom -> max 0.0 (-m)

    let private codeFor flange (r: RestraintPoint) = if flange = Top then r.Top else r.Bottom

    /// Segments for one flange: consecutive restraint points on that flange. Both unit ends must be listed.
    let segments (len: float) (flange: Flange) (pts: RestraintPoint list) =
        let tol = 1.0
        let fname = if flange = Top then "top" else "bottom"
        let restrained =
            pts |> List.choose (fun p -> codeFor flange p |> Option.map (fun t -> p, t)) |> List.sortBy (fun (p, _) -> p.X)
        for x in [ 0.0; len ] do
            if not (restrained |> List.exists (fun (p, _) -> abs (p.X - x) <= tol)) then
                failwithf "restraints: the unit end at x = %.0f mm must be listed with a restraint to the %s flange" x fname
        for p, t in restrained do
            if p.X < -tol || p.X > len + tol then
                failwithf "restraints: x = %.0f mm is outside the unit (L = %.0f mm)" p.X len
            let atEnd = p.X <= tol || abs (p.X - len) <= tol
            if t = RU && not atEnd then
                failwithf "restraints: U for the %s flange at x = %.0f mm is only allowed at a free end" fname p.X
            if t = RC && abs (p.X - len) <= tol then
                failwithf "restraints: C for the %s flange at the end of the unit has no segment after it" fname
        restrained |> List.pairwise |> List.filter (fun ((a, _), (b, _)) -> b.X - a.X > tol)

    /// Member moment checks for every flange segment and every combination (ULS combinations only).
    /// Mirrors Uls.checkCombination, with M* taken from the RFEM diagram. RFEM gives no load positions, so kl
    /// comes from the factor box by the critical flange: top flange (sagging) uses the "load ↓" value,
    /// bottom flange (hogging) the "load ↑" value; free (U) tips use the tip values.
    let segmentChecks (inp: RfemDesignInput) (combos: RfemCombo list) : SegmentCheck list =
        let s, grade, len = inp.Section, inp.Grade, inp.Length
        let sm = Capacity.sectionMomentX s grade
        [ for c in combos do
              let sts = c.Stations
              let m x = valueAt (fun st -> st.My) sts x
              let _, peak = maxOn (fun st -> st.My) abs sts 0.0 len
              let tolM = 0.01 * abs peak
              for flange in [ Top; Bottom ] do
                  let fc v = compressive flange v
                  let _, mcAll = maxOn (fun st -> st.My) fc sts 0.0 len
                  let kr, cont = if flange = Top then inp.K.KrTop, inp.K.ContinuousTop else inp.K.KrBottom, inp.K.ContinuousBottom
                  let contCheck x1 x2 ends note =
                      let xm, mv = maxOn (fun st -> st.My) fc sts x1 x2
                      let mcv = fc mv
                      if mcv <= tolM then None
                      else
                          let cap: MemberMoment =
                              { Le = 0.0; Mo = infinity; AlphaS = 1.0; AlphaM = 1.0; AlphaMOverridden = false
                                Ms = sm.Ms; PhiMb = sm.PhiMs; PhiMs = sm.PhiMs }
                          Some
                              { Combo = c.Id; Flange = flange; X1 = x1; X2 = x2; Ends = ends; Length = x2 - x1
                                Kt = 1.0; Kl = 1.0; Kr = 1.0
                                M2 = m (x1 + (x2 - x1) / 4.0); M3 = m ((x1 + x2) / 2.0); M4 = m (x1 + 3.0 * (x2 - x1) / 4.0)
                                Mm = mcv; XAtMm = xm; MmSigned = mv; AlphaMFormula = 1.0; AlphaMBasis = "continuous restraint"
                                MemberCap = cap; Utilisation = mcv / cap.PhiMb; KlBasis = "continuous restraint"
                                KlOverridden = false; Note = note }
                  if fc mcAll > tolM then
                      if cont then
                          match contCheck 0.0 len "cont." "" with
                          | Some r -> yield r
                          | None -> ()
                      else
                          for (p1, t1), (p2, t2raw) in segments len flange inp.Restraints do
                              let t2 = if t2raw = RC then RL else t2raw
                              if t1 = RC then
                                  match contCheck p1.X p2.X ("C" + RestraintType.code t2raw) "continuously restrained (C): φMb = φMsx" with
                                  | Some r -> yield r
                                  | None -> ()
                              else
                                  let xc, mv = maxOn (fun st -> st.My) fc sts p1.X p2.X
                                  let mcs = fc mv
                                  if mcs > tolM then
                                      let l = p2.X - p1.X
                                      let q f = p1.X + l * f / 4.0
                                      let m2, m3, m4 = m (q 1.0), m (q 2.0), m (q 3.0)
                                      let _, mmAll = maxOn (fun st -> st.My) abs sts p1.X p2.X
                                      let amFormula = Capacity.alphaMFormula mmAll m2 m3 m4
                                      let cantilever = (t1 = RU || t2 = RU)
                                      let amAuto, amBasis =
                                          if cantilever then 1.25, "Table 5.6.2 (cantilever, lower value – override if UDL: 2.25)"
                                          else amFormula, "Cl. 5.6.1.1(a)(iii)"
                                      let am, amOver, amBasisUsed =
                                          match (if flange = Top then p1.AlphaMTop else p1.AlphaMBottom) with
                                          | Some v -> v, true, "override"
                                          | None -> amAuto, false, amBasis
                                      let ktv = Uls.kt s l t1 t2
                                      let klAuto, klBasis =
                                          match flange, cantilever with
                                          | Top, false -> inp.K.KlDown, "factor box, top flange (load ↓)"
                                          | Bottom, false -> inp.K.KlUp, "factor box, bottom flange (load ↑)"
                                          | Top, true -> inp.K.KlTipDown, "factor box, free tip (load ↓)"
                                          | Bottom, true -> inp.K.KlTipUp, "factor box, free tip (load ↑)"
                                      let kl, klOver, klBasisUsed =
                                          match (if flange = Top then p1.KlOverrideTop else p1.KlOverrideBottom) with
                                          | Some v -> v, true, "override"
                                          | None -> klAuto, false, klBasis
                                      let le = Capacity.effectiveLength ktv kl kr l
                                      let cap0 = Capacity.memberMoment s grade Units.E_MPa le am amOver
                                      let flr =
                                          match Capacity.fullLateralRestraintLength s grade with
                                          | Some lim when not cantilever && l <= lim -> Some lim
                                          | _ -> None
                                      let cap = if flr.IsSome then { cap0 with PhiMb = cap0.PhiMs } else cap0
                                      yield
                                          { Combo = c.Id; Flange = flange; X1 = p1.X; X2 = p2.X
                                            Ends = RestraintType.code t1 + RestraintType.code t2; Length = l
                                            Kt = ktv; Kl = kl; Kr = kr; M2 = m2; M3 = m3; M4 = m4
                                            Mm = mcs; XAtMm = xc; MmSigned = mv; AlphaMFormula = amFormula
                                            AlphaMBasis = amBasisUsed; MemberCap = cap; Utilisation = mcs / cap.PhiMb
                                            KlBasis = klBasisUsed; KlOverridden = klOver
                                            Note =
                                              (match flr with
                                               | Some lim -> sprintf "full lateral restraint, Cl. 5.3.2.4 (l ≤ %.2f m): φMb = φMsx" (lim / 1000.0)
                                               | None -> "") } ]

    /// φMbx governing at x for the flange the moment at x compresses (φMsx if no segment applies)
    let private phiMbAt (checks: SegmentCheck list) (combo: string) (mAtX: float) (x: float) (phiMs: float) =
        let flange = if mAtX >= 0.0 then Top else Bottom
        checks
        |> List.filter (fun c -> c.Combo = combo && c.Flange = flange && x >= c.X1 - 1.0 && x <= c.X2 + 1.0)
        |> List.map (fun c -> c.MemberCap.PhiMb)
        |> function
            | [] -> phiMs
            | l -> List.min l

    /// Largest spacing between consecutive restraint points that restrain either flange (mm)
    let maxRestraintSpacing (len: float) (pts: RestraintPoint list) =
        let xs =
            (0.0 :: len :: (pts |> List.filter (fun p -> p.Top.IsSome || p.Bottom.IsSome) |> List.map (fun p -> p.X)))
            |> List.filter (fun x -> x >= 0.0 && x <= len)
            |> List.distinct
            |> List.sort
        xs |> List.pairwise |> List.map (fun (a, b) -> b - a) |> List.fold max 0.0

    /// Full design of one RFEM unit: ULS combinations for strength, SLS deflections for serviceability.
    let design (inp: RfemDesignInput) (uls: RfemCombo list) (sls: RfemDeflection list) : RfemDesignResult =
        let s, grade, len = inp.Section, inp.Grade, inp.Length
        let warnings = ResizeArray<string>()
        let smx = Capacity.sectionMomentX s grade
        let smy =
            try Some(Members.sectionMomentY s grade)
            with e -> warnings.Add e.Message; None
        let rx, ry = Members.radii s
        let lex = defaultArg inp.LeX len
        let ley = defaultArg inp.LeY (maxRestraintSpacing len inp.Restraints)
        let ncx = Members.compression s grade lex rx inp.AlphaB
        let ncy = Members.compression s grade ley ry inp.AlphaB
        let sh = Capacity.shear s grade
        let segs = segmentChecks inp uls
        let combined =
            [ for c in uls do
                  for st in c.Stations do
                      let mbx = phiMbAt segs c.Id st.My st.X smx.PhiMs
                      if smy.IsNone && abs st.Mz > 0.01 * smx.PhiMs then
                          warnings.Add(sprintf "%s: minor axis moment ignored (%s)" c.Id s.Designation)
                      yield Members.combined s grade smx smy ncx ncy c.Id st.X (-st.N) st.My (if smy.IsSome then st.Mz else 0.0) mbx ]
        let shears =
            [ for c in uls do
                  let x, v = maxOn (fun st -> st.Vz) abs c.Stations 0.0 len
                  yield { Combo = c.Id; X = x; VStar = abs v; PhiVv = sh.PhiVv; Utilisation = abs v / sh.PhiVv } ]
        let defl =
            match sls with
            | [] -> None
            | _ ->
                let lim0 = len / inp.DeflectionRatio
                let lim = match inp.DeflectionAbs with Some a -> min a lim0 | None -> lim0
                let d = sls |> List.maxBy (fun d -> abs d.Uz)
                Some { Combo = d.Combo; X = d.X; Delta = abs d.Uz; Limit = lim; Utilisation = abs d.Uz / lim }
        { MomentX = smx
          MomentY = smy
          CompressionX = ncx
          CompressionY = ncy
          Shear = sh
          Segments = segs
          Combined = combined
          ShearChecks = shears
          Deflection = defl
          Warnings = warnings |> Seq.distinct |> List.ofSeq }
