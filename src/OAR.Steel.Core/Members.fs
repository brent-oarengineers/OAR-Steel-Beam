namespace OAR.Steel

open System

/// AS 4100 Section 6 compression member capacity, with all working kept (N, mm, MPa).
type CompressionCapacity =
    { /// form factor kf = Ae / Ag, Cl. 6.2.2
      Kf: float
      /// fy used for Ns: the lower of flange and web, MPa
      Fy: float
      Ns: float
      PhiNs: float
      Le: float
      /// radius of gyration about the buckling axis, mm
      R: float
      /// modified slenderness λn = (le/r) sqrt(kf) sqrt(fy/250), Cl. 6.3.3
      LambdaN: float
      /// member section constant αb, Table 6.3.3(A)/(B)
      AlphaB: float
      /// true when αb came from a user override
      AlphaBOverridden: bool
      AlphaC: float
      Nc: float
      PhiNc: float }

/// Section 8 combined actions at one station of one combination (N, N.mm). Utilisations are
/// demand / capacity (≤ 1.0 passes); NaN where the check does not apply.
type CombinedCheck =
    { Combo: string
      X: float
      /// design axial force, compression positive
      NStar: float
      Mx: float
      My: float
      PhiMrx: float
      PhiMry: float
      /// Cl. 8.3.4 section capacity, biaxial bending
      Section: float
      /// Cl. 8.4.2 in-plane member capacity about x
      PhiMix: float
      InPlane: float
      /// Cl. 8.4.4 out-of-plane member capacity about x (uses the segment φMbx at this station)
      PhiMox: float
      OutOfPlane: float
      /// Cl. 8.4.5 biaxial member capacity
      PhiMiy: float
      Biaxial: float
      /// the worst of the four
      Utilisation: float
      Basis: string }

module Members =

    [<Literal>]
    let phi = 0.9

    let private isI (s: Section) =
        match s.Family with
        | UB
        | UC
        | WB -> true
        | _ -> false

    let private fyMin (s: Section) (grade: int) =
        let f, w = Sections.fy s grade
        min f w

    /// Radii of gyration (rx, ry), mm
    let radii (s: Section) = sqrt (s.Ix / s.Ag), sqrt (s.Iy / s.Ag)

    /// Minor axis elastic and plastic moduli of a doubly symmetric I-section (mm3)
    let minorModuli (s: Section) =
        let zy = 2.0 * s.Iy / s.bf
        let sy = 2.0 * s.tf * s.bf * s.bf / 4.0 + (s.d - 2.0 * s.tf) * s.tw * s.tw / 4.0
        zy, sy

    /// Section moment capacity about the minor axis, AS 4100 Cl. 5.2, for UB / UC / WB.
    /// The flange outstands carry maximum compression at the free edge and zero at the web:
    /// Table 5.2 limits λep 9 / λey 25 (HR), 8 / 22 (HW).
    let sectionMomentY (s: Section) (grade: int) : SectionMoment =
        if not (isI s) then
            failwithf "%s: minor axis section capacity is only implemented for UB, UC and WB sections" s.Designation
        let fyf, fyw = Sections.fy s grade
        let outstand = (s.bf - s.tw) / 2.0
        let lf = outstand / s.tf * sqrt (fyf / 250.0)
        let lp, ly = (if s.Family = WB then 8.0, 22.0 else 9.0, 25.0)
        let flange: ElementSlenderness = { Element = "flange"; Lambda = lf; LambdaP = lp; LambdaY = ly }
        // the web lies on the neutral axis for minor axis bending: never governs
        let web: ElementSlenderness = { Element = "web"; Lambda = 0.0; LambdaP = 1.0; LambdaY = 1.0 }
        let zy, sy = minorModuli s
        let zc = min sy (1.5 * zy)
        let cls, ze =
            if lf <= lp then Compact, zc
            elif lf <= ly then NonCompact, zy + (ly - lf) / (ly - lp) * (zc - zy)
            else Slender, zy * (ly / lf)
        let ms = fyf * ze
        ignore fyw
        { Flange = flange
          Web = web
          Governing = "flange"
          Class = cls
          Ze = ze
          Fy = fyf
          Ms = ms
          PhiMs = phi * ms }

    /// Form factor kf = Ae / Ag, Cl. 6.2.2 – 6.2.4. Effective widths with λey from Table 6.2.4:
    /// outstands 16 (HR) / 14 (HW); webs and RHS walls 45 (HR) / 35 (HW) / 40 (CF).
    let formFactor (s: Section) (grade: int) =
        let fyf, fyw = Sections.fy s grade
        let eff (b: float) (t: float) (fy: float) (ley: float) =
            let l = b / t * sqrt (fy / 250.0)
            if l <= ley then b else b * ley / l
        let ae =
            match s.Family with
            | UB
            | UC
            | WB ->
                let ley_o, ley_w = (if s.Family = WB then 14.0, 35.0 else 16.0, 45.0)
                let bo = (s.bf - s.tw) / 2.0
                let dw = s.d - 2.0 * s.tf
                s.Ag - 4.0 * (bo - eff bo s.tf fyf ley_o) * s.tf - (dw - eff dw s.tw fyw ley_w) * s.tw
            | PFC ->
                let bo = s.bf - s.tw
                let dw = s.d - 2.0 * s.tf
                s.Ag - 2.0 * (bo - eff bo s.tf fyf 16.0) * s.tf - (dw - eff dw s.tw fyw 45.0) * s.tw
            | RHS
            | SHS ->
                let t = s.tw
                let bc = s.bf - 2.0 * t
                let dc = s.d - 2.0 * t
                s.Ag - 2.0 * (bc - eff bc t fyf 40.0) * t - 2.0 * (dc - eff dc t fyf 40.0) * t
        min 1.0 (ae / s.Ag)

    /// Member section constant αb, AS 4100:2020 Table 6.3.3(A) (kf = 1.0) and Table 6.3.3(B) (kf < 1.0):
    ///   hot-rolled UB / UC, flange ≤ 40 mm:        0 (A), 0 (B);   flange > 40 mm: 1.0 (A), 1.0 (B, "other")
    ///   welded H / I (WB), as-rolled plate ≤ 40 mm: 0.5 (A), 0.5 (B); flange > 40 mm: 1.0
    ///     (WB fabricated from flame-cut plates is 0 in Table (A): use the αb override on the tab)
    ///   hot-rolled channels (PFC):                  0.5 (A), 1.0 (B, "other")
    ///   cold-formed RHS / SHS (non-stress relieved): -0.5 (A), -0.5 (B)
    let alphaB (s: Section) (kf: float) =
        let full = kf >= 0.999
        match s.Family with
        | UB
        | UC -> if s.tf > 40.0 then 1.0 else 0.0
        | WB -> if s.tf > 40.0 then 1.0 else 0.5
        | PFC -> if full then 0.5 else 1.0
        | RHS
        | SHS -> -0.5

    /// Slenderness reduction factor αc, Cl. 6.3.3
    let alphaC (lambdaN: float) (alphaB: float) =
        let aa = 2100.0 * (lambdaN - 13.5) / (lambdaN * lambdaN - 15.3 * lambdaN + 2050.0)
        let lam = lambdaN + aa * alphaB
        let eta = max 0.0 (0.00326 * (lam - 13.5))
        let r = lam / 90.0
        let xi = (r * r + 1.0 + eta) / (2.0 * r * r)
        min 1.0 (xi * (1.0 - sqrt (1.0 - (90.0 / (xi * lam)) ** 2.0)))

    /// Member capacity in axial compression, Cl. 6.3.3, buckling about the axis with radius r
    let compression (s: Section) (grade: int) (le: float) (r: float) (alphaBOverride: float option) : CompressionCapacity =
        let kf = formFactor s grade
        let fy = fyMin s grade
        let ns = kf * s.Ag * fy
        let ab, overridden =
            match alphaBOverride with
            | Some v -> v, true
            | None -> alphaB s kf, false
        let ln = le / r * sqrt kf * sqrt (fy / 250.0)
        let ac = if le <= 0.0 then 1.0 else alphaC ln ab
        { Kf = kf
          Fy = fy
          Ns = ns
          PhiNs = phi * ns
          Le = le
          R = r
          LambdaN = ln
          AlphaB = ab
          AlphaBOverridden = overridden
          AlphaC = ac
          Nc = ac * ns
          PhiNc = phi * ac * ns }

    /// Design section capacity in axial tension, Cl. 7.2, gross-section yield only (φ Ag fy).
    /// The net-section fracture check (0.85 kt An fu) needs the connection and is not made here.
    let tensionPhi (s: Section) (grade: int) = phi * s.Ag * fyMin s grade

    /// Section 8 combined actions at one station. n > 0 compression, n < 0 tension.
    /// Uses the general Section 8 expressions; the higher-tier expressions for compact, doubly symmetric
    /// I-sections with kf = 1.0 (Cl. 8.3.2(b), 8.3.3(b), 8.3.4(b)) are used where they apply, with βm = -1
    /// (conservative) in Cl. 8.4.2.2 so the in-plane capacity reduces to Ms (1 - N*/φNc).
    let combined
        (s: Section)
        (grade: int)
        (smx: SectionMoment)
        (smy: SectionMoment option)
        (ncx: CompressionCapacity)
        (ncy: CompressionCapacity)
        (combo: string)
        (x: float)
        (n: float)
        (mx: float)
        (my: float)
        (phiMbx: float)
        : CombinedCheck =
        let mx = abs mx
        let my = abs my
        let phiNs = ncx.PhiNs
        let phiNt = tensionPhi s grade
        let higherTier = isI s && smx.Class = Compact && ncx.Kf >= 0.999
        let higherTierY = isI s && (smy |> Option.exists (fun m -> m.Class = Compact)) && ncx.Kf >= 0.999
        let phiMsy = smy |> Option.map (fun m -> m.PhiMs) |> Option.defaultValue nan
        let ratioN = if n >= 0.0 then n / phiNs else -n / phiNt
        // Cl. 8.3.2, 8.3.3 reduced section capacities
        let phiMrx =
            if higherTier then min smx.PhiMs (1.18 * smx.PhiMs * (1.0 - ratioN))
            else smx.PhiMs * (1.0 - ratioN)
        let phiMry =
            if higherTierY then min phiMsy (1.19 * phiMsy * (1.0 - ratioN * ratioN))
            else phiMsy * (1.0 - ratioN)
        // Cl. 8.3.4 biaxial section capacity
        let section =
            if my <= 0.0 then mx / phiMrx
            elif higherTier && higherTierY then
                let g = min 2.0 (1.4 + ratioN)
                (mx / phiMrx) ** g + (my / phiMry) ** g
            else ratioN + mx / smx.PhiMs + my / phiMsy
        let phiMix, phiMox, phiMiy, inPlane, outPlane, biax =
            if n >= 0.0 then
                // compression: Cl. 8.4.2.2, 8.4.4.1, 8.4.5.1
                let mix = smx.PhiMs * (1.0 - n / ncx.PhiNc)
                let mox = phiMbx * (1.0 - n / ncy.PhiNc)
                let miy = phiMsy * (1.0 - n / ncy.PhiNc)
                let mcx = min mix mox
                let b = if my <= 0.0 then mx / mcx else (mx / mcx) ** 1.4 + (my / miy) ** 1.4
                mix, mox, miy, mx / mix, mx / mox, b
            else
                // tension: Cl. 8.4.2.3, 8.4.4.2, 8.4.5.2
                let nt = -n
                let mix = phiMrx
                let mox = min phiMrx (phiMbx * (1.0 + nt / phiNt))
                let mtx = min mix mox
                let b = if my <= 0.0 then mx / mtx else (mx / mtx) ** 1.4 + (my / phiMry) ** 1.4
                mix, mox, phiMry, mx / mix, mx / mox, b
        let checks = [ "Cl. 8.3.4 section", section; "Cl. 8.4.2 in-plane", inPlane; "Cl. 8.4.4 out-of-plane", outPlane; "Cl. 8.4.5 biaxial", biax ]
        let basis, worst = checks |> List.filter (fun (_, v) -> not (Double.IsNaN v)) |> List.maxBy snd
        { Combo = combo
          X = x
          NStar = n
          Mx = mx
          My = my
          PhiMrx = phiMrx
          PhiMry = phiMry
          Section = section
          PhiMix = phiMix
          InPlane = inPlane
          PhiMox = phiMox
          OutOfPlane = outPlane
          PhiMiy = phiMiy
          Biaxial = biax
          Utilisation = worst
          Basis = basis }
