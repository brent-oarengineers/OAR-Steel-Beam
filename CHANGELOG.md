# OAR Steel – changelog

Each version that reaches `main` is built, tested and published automatically as a GitHub Release.
The calc sheet shows the version it was calculated with (title block, under the green bar).

## v0.9.6 – RFEM tab: section and grade override dropdowns; override withholds deflection
- **Section override** on the RFEM tab is now a dropdown of the sections in the RFEM section's family (e.g. every UB for a UB from RFEM, largest first; every section if the family isn't recognised or the add-in isn't loaded). Another family's section can still be typed in – Excel warns, and you can keep it.
- **Grade override** is a dropdown too: 250, 300, 350, 400, 450.
- **Section override withholds the deflection check**: RFEM's forces and deflections were found with RFEM's section, so when the override differs from it the deflection row shows **RE-RUN RFEM** (no utilisation, so it drops out of Max utilisation / Governs), the status reads **PASS – RE-RUN RFEM** (amber) instead of PASS, and a red note under the summary names RFEM's section and says to change it in RFEM and re-run. Strength checks still run with RFEM's forces as a quick what-if. A grade override alone doesn't withhold anything.
- Template (**OAR - RFEM Steel Member Design.xlsx**, hidden helper columns Z:AA). Existing tabs keep the plain cells – copy a tab from the new template to get the dropdowns, the amber status and the note; on an existing tab an overridden section's deflection row shows "–" with "section overridden" in its CO · x cell.

## v0.9.5 – RFEM model name; restraints table sizes itself
- **Import from RFEM** now records the name of the model it read (the active one). With several models open in RFEM it listed all of their names, so the tab's "RFEM model / imported" line showed the wrong model first. The members, forces and deflections always came from the active model – only the name was wrong. Re-run Import from RFEM to correct the line.
- **The RFEM tab's restraints table sizes itself**: it shows the rows in use plus 2 empty ones and hides the rest of its 40 rows, so a beam with a few restraints takes a few rows. Type in a spare row and the next one appears; Subdivide, Show all rows and every edit re-fit it. At print / PDF (and Tidy for print) all its empty rows are hidden. Works on existing RFEM tabs too (template: sheet name OAR_FitRestraints = B49:J88). Note: when the table grows or shrinks by a row, Excel's undo list is cleared for that edit (Excel clears it whenever rows are hidden or shown).

## v0.9.4 – Graphics on the sheet
- **View graphics > Place on sheet**: puts the picture showing in the window (the case picked and the ticked parts – e.g. restraints and moment capacity) on the sheet, below the calcs on its own page, and adds it to the print area, so the calcs and the graphics print or export to PDF together. Works on beam sheets and RFEM tabs.
- The picture is **redrawn from the sheet at every print / PDF and at OAR > Tidy for print**, so what prints is current; a small caption above it says when it was last redrawn. It isn't redrawn on every edit (that would clear Excel's undo). Click Place on sheet again to change the case or the parts shown; delete the picture to drop it (the print area then still includes its rows – reset it if needed).

## v0.9.3 – RFEM envelope: governing combination per segment
- **View graphics, RFEM envelope**: each segment's φMb line is now the φMb of the combination with the highest share used in that segment, named on the label (e.g. "CO9 · φMb bot. = 254 kN·m · 99%"), and that combination's own moment diagram is drawn over the grey band in that segment (dark line). Before, the line was the lowest φMb of any combination while the band was the largest moment of any combination – different combinations with different αm – so the moment could appear to exceed the capacity when every check passed. The grey band can still pass a φMb line where another combination has more moment but a higher φMb (better αm); the dark curve is the one checked against that line.
- **Hover readout** on an RFEM tab now also gives the segment check at the cursor on each flange: φMb and share used, and for the envelope the governing combination.

## v0.9.2 – Subdivide fills the restraints table; stepped φMb envelope
- **OAR > Subdivide** (RFEM group) on an RFEM tab: asks for n equal segments, the top and bottom flange codes (default L / L) and what provides the restraint (default "Fly brace"), then **writes the rows into the restraints table** – e.g. 6 segments = 5 rows at L/6 – as a starting point you edit as usual. The end rows are kept; *Replace* (on by default) clears the other intermediate rows first, otherwise the new rows are only added where there isn't one already within 1 mm. The table is re-sorted by x.
- This replaces v0.9.1's "Equally spaced restraints" row (row 47), which added restraints you couldn't see or edit in the table. It's gone from the template; tabs made from the v0.9.1 template still work (leave its n blank, or clear row 47).
- **φMb lines joined into a stepped envelope**: on the moment diagram (RFEM tabs and beam sheets), each flange's φMb lines are now joined with dashed red verticals – up from the zero line at the start, at each change between segments, and back down at the end.

## v0.9.1 – RFEM graphics, equally spaced restraints
- **View graphics on an RFEM member tab**: OAR > View graphics now works on the RFEM tabs as well as the steel beam sheets. It lists the ULS envelope, every ULS combination and every SLS combination (with their RFEM names), and draws for the one picked:
  - the member with its end nodes and length, and the **flange restraints strip** (codes, and the segment lengths between each flange's restraints – the same strip as the beam sheet, including the equally spaced restraints below);
  - **shear Vz and bending moment My** from RFEM (sagging plotted down), plus axial force N where there is any;
  - the **member moment capacity φMb of every segment** as dashed red lines on the moment diagram, labelled with φMb and the share used – the tab's own segment checks;
  - for an SLS combination, the **deflection relative to the unit ends**.
  Hover for the values at a point; Refresh, Save PDF and Print as for the beam sheet. The window follows the tab in front, beam sheet or RFEM tab. Loads, Reactions and Deflection limit are hidden on an RFEM tab (RFEM gives no loads).
- **Equally spaced restraints** on the RFEM tab: new row above the restraints table – *n equal segments*, with the restraint code for each flange (default L / L). n = 6 adds 5 restraints at L/6 (e.g. fly braces), on top of the table; a table row at the same x takes its place, so one brace that differs can still be entered there. Blank n = none. The Design Summary's restraint count includes them.
- **Import date fixed**: the RFEM Data sheet stored the import time as a date number, so the tab showed "imported 46366.6166…". Now stored as text ("10 Dec 2026 14:48") – re-run Import from RFEM.
- **RFEM unlocks straight after the import**: RFEM showed "Application is locked by connection of an external application" until Windows dropped the idle connection (about 100 s). The add-in now lets it go after 1 s.
- "Members in unit" on the RFEM tab renamed **RFEM members (in order)** – it lists the RFEM member numbers in the unit, not a count.
- Template: **OAR - RFEM Steel Member Design.xlsx** updated (equal segments row 47, passed to OAR.RFEMRESULTS / OAR.RFEMSEGMENTS as a new optional last argument). Existing RFEM tabs keep working without it; to use equal segments on an existing workbook, copy a tab from the new template.

## v0.9.0 – RFEM steel member design
- **OAR > RFEM > Import from RFEM**: reads the active RFEM 6 model straight from RFEM (its WebService, through Dlubal's own C# client) – no Python script, no export. Members, member sets, load combinations and their design situations, member forces at every result point, and SLS deflections go onto a hidden **RFEM Data** sheet in the job workbook. Re-run after any change in RFEM; the restraints on the tabs are kept.
  - RFEM must be open with the model calculated, and its WebService server running (RFEM > Options > Program Options > Web Services, port 8081).
  - Design units: every member set (members chained end to end through their nodes; a member running backwards is flipped, with Vz and Mz sign-corrected), plus every member that is in no set.
  - ULS / SLS from each combination's design situation. Assign *Member result intermediate points* (e.g. 0.1L) to the members in RFEM, or the diagrams have points at the nodes only.
- New template **OAR - RFEM Steel Member Design.xlsx** (Calc Templates), one tab per design unit, in the house calc style:
  - pick the unit from a drop-down; section and grade come from RFEM (override cells for sections named differently);
  - the restraint table and factor box of the steel beam sheet (F / P / L / U / C per flange, αm and kl overrides, kl, kr, continuous restraint), 40 rows;
  - checks: φMsx, φMbx top and bottom flange (per segment), shear, compression, tension, Cl 8.3, 8.4.2, 8.4.4, 8.4.5 combined actions, and SLS deflection, each with the governing combination and location; page 3 shows the working.
- New worksheet functions OAR.RFEMRESULTS and OAR.RFEMSEGMENTS.
- Not yet: the RFEM view in View graphics (v0.9.1).

### Engine (from the previous merge)
- New `Members` module (AS 4100 Sections 6 and 8): form factor kf (Cl. 6.2), member section constant αb from Tables 6.3.3(A) and (B) (hot-rolled UB/UC 0; channels 0.5 for kf = 1.0 and 1.0 for kf < 1.0; welded from as-rolled plate 0.5; cold-formed RHS/SHS −0.5; overridable), compression member capacity (Cl. 6.3.3), minor-axis section moment capacity for UB/UC/WB (Cl. 5.2), gross-yield tension φNt, and combined actions: Cl. 8.3 section (incl. biaxial), Cl. 8.4.2 in-plane, Cl. 8.4.4 out-of-plane and Cl. 8.4.5 biaxial member capacity, for compression and tension.
- New `Rfem` module: designs one RFEM design unit (member or member set) from the stations written by `rfem_reader.py`. Member moment segments per flange from the restraints table (same codes, kt, αm and overrides as the beam sheet; kl from the factor box by critical flange, since RFEM gives no load positions), combined actions at every station of every ULS combination (φMbx from the segment covering that station), shear, and SLS deflection relative to the unit ends.
- Benchmarked against the RFEM 6 Steel Design add-on: roof beam 530UB82, 23 m with L/L restraints at L/6 – 0.942 (identical); beam-column 250UC72.9 with 600 kN compression and biaxial bending – η Cl. 8.4.5 = 0.954 against RFEM's 0.952 with RFEM's settings (αb 0.5, kl 1.4). Benchmark data in `tests/OAR.Steel.Tests/Data`.

## v0.8.11 – CHECK INPUTS with the reason, instead of #REF!
- An RHS / SHS with a grade it isn't made in (e.g. the default Grade 300) used to show #REF! through the strength rows. Now:
  - the Status box reads **CHECK INPUTS**, and the line under Max utilisation gives the reason, e.g. `200x200x9 SHS comes in C350L0 or C450L0 only: set the steel grade to 350 (C350L0) or 450 (C450L0) (got 300)`;
  - the Grade cell turns red;
  - the utilisation column shows blank instead of #REF!, so Max utilisation stays readable.
- Same for **any input error** the add-in reports – e.g. `row 3: point load position 4150 is outside the span (0 to 3900)` after shortening a beam, or a restraint beyond the end: CHECK INPUTS plus the message, instead of PENDING and #REF! everywhere. (A hidden cell `InputError` picks up the first "#OAR!" message from the section, strength and serviceability results.)
- Update both the add-in (message) and the template (Design Summary). Existing sheets: set the grade to 350.

## v0.8.10 – serviceability patterns in View graphics
- The **Serviceability** list in View graphics now has the same Q patterns as the sheet's deflection checks: for G + ψl·Q, G + ψs·Q and **Q only**, Q on the whole beam, then on the backspan only (`-span`) and the overhang only (`-cant`) – or on each span only (`-span1`, `-span2`) for a two-span beam. Each has its deflection limit line (Δg+ψl·q, Δg+ψs·q or Δq; over an overhang L = 2 × overhang).
- Q only moved from *Load cases* to *Serviceability* (with its patterns), so it isn't listed twice.
- Add-in update only.

## v0.8.9 – moment capacity on the View graphics moment diagram
- **Moment capacity lines** (tick box *Moment capacity*, on by default): for a strength combination, the moment diagram gets a dashed red line at the member moment capacity φMb of each segment it checks, labelled with φMb and the share used, e.g. `φMb top = 182 kN·m · 34% used` – the same style as the deflection limit lines. Top-flange segments (sagging) are drawn on the sagging side, bottom-flange segments (hogging) on the hogging side, each over its own length between restraints.
- Neighbouring segments of one flange with the same φMb (purlins at equal spacing) are drawn as one line. For the Envelope, each segment shows its lowest φMb and highest share used over the combinations.
- The moment panel is drawn taller when the lines are on, since its scale has to reach the capacities.
- The values are the sheet's own segment checks (same restraints, k factors, αm and combinations). No lines on load cases or serviceability cases, or when the restraints table can't be read.
- Add-in update only.

## v0.8.8 – one OAR ribbon tab
- The Steel beam group now goes on the shared **OAR** tab (`idQ="oar:OarTab"`), the same tab OAR Concrete, OAR Timber and OAR Project use, instead of a tab of its own. Excel used to show two tabs both called "OAR".
- Add-in update only; no change to the template or the calculations.

## v0.8.7 – restraint dimensions in View graphics
- The flange restraints strip now has dimension lines: the distances between the top flange restraints above the codes, and between the bottom flange restraints below them, including to the beam ends. These are the segment lengths the member checks use, so the restraint layout can be checked at a glance. Also printed.
- Add-in update only.

## v0.8.6 – updates at every Excel start (OAR Loader)
- OAR Steel is now loaded by the shared **OAR Loader** (new repo `OAR-Excel-Loader`), which also loads OAR Timber and OAR Concrete. Each time Excel starts it loads the approved OAR Steel version from the office share, copying it to the PC first when it's new. No logging out and no script to run after a release: close and reopen Excel.
- The release zip now includes `VERSION.txt` (the approved version, read by the loader).
- `Install-OARSteel.cmd` now just runs the loader's installer, so an old Startup shortcut to it does no harm.
- **One-off per PC** (after the loader's first release is on the share): with Excel closed, double-click `Add-Ins\OAR Loader\Install-OARAddins.cmd`.
- No change to the add-in, the template or the calculations.

## v0.8.5 – ribbon button renamed to View graphics
- **OAR > Review loads** is now **OAR > View graphics** (it shows moments, shear, deflection and reactions, not just loads). Window title and messages renamed to match; nothing else changes.

## v0.8.4 – Review loads: portrait PDF option, deflection limit line
- **Portrait** tick box beside Save PDF / Print… in the Review loads window: ticked, the page is A4 portrait (taller diagrams, to sit with the portrait calc sheets); unticked it stays landscape. Text prints the same size either way; long load labels shorten to fit the narrower page.
- **Deflection limit line** (tick box *Deflection limit*, on by default): for the cases that have a limit in the Serviceability Criteria table, the deflection diagram gets a dashed red line at the limit with its value and how much of it is used, e.g. `limit L/300 = 20.0 mm · 40% used`. One line per span (L = that span) and one over an overhang (L = 2 × overhang), drawn on the side the beam deflects to; where the max-mm cap governs it says so. Applies to G (Δg), Q (Δq), G + ψl·Q, G + ψs·Q and the wind serviceability cases (Δws). Strength combinations and unfactored wind cases have no limit, so no line.
- Add-in update only.

## v0.8.3 – Review loads follows the active tab; flange restraints strip
- With the Review loads window open, switching to another steel beam tab (or another workbook with one in front) points the window at that beam and redraws. The selected case is kept when the new beam has it (e.g. ULS2), otherwise the first one is shown.
- Tabs that aren't beam sheets are ignored: the window keeps showing the last beam.
- **Flange restraints strip** in the window (tick box *Restraints*, also printed): a beam line with the restraint code entered for each point, above the line for the top flange and below it for the bottom flange – e.g. F above and below at the supports, L above only at purlins, U at a free cantilever tip. A C (continuous) is drawn as a band to the next restraint, and a flange set to Continuous in the factor box as a band over the whole beam. It shows the table as entered, as a check on the input; a mistake in the table is reported in the strip.
- Add-in update only.

## v0.8.2 – Review loads follows the sheet
- The Review loads window now **refreshes by itself** when a cell is edited: change a load, span, section, combination tick or factor and the picture redraws, keeping the selected case and tick boxes. It waits for Excel to recalculate first, a paste of several cells gives one refresh, and the sheet keeps the focus so you can keep typing.
- Edits on other tabs count too (e.g. a reaction linked from another beam). **Refresh from sheet** stays for anything that changes without an edit.
- Add-in update only.

## v0.8.1 – print the Review loads window
- **Save PDF** and **Print…** buttons in the Review loads window. They put what is showing (the selected case or combination and the ticked parts: loads, reactions, shear, moment, deflection) on one A4 landscape page with a header (OAR, job no., project, beam ref, date, by) taken from the sheet.
- Save PDF writes the file directly (through Windows' "Microsoft Print to PDF"), offers the workbook's folder and a name like `B1 ULS6 - loads and analysis.pdf`, then opens it. Print… goes through the normal print dialog.
- The page is drawn as vectors, not a screenshot, so it stays sharp. Add-in update only.

## v0.8.0 – Review loads window
- **New ribbon button OAR > Review loads**: opens a window that draws the active beam to scale with its supports and, for whatever is picked in the list on the left:
  - **Loads** – UDLs as shaded blocks and point loads as arrows, each labelled with its description and value. For a combination the factor is shown (e.g. `1.4 × 70.0 = 98.0 kN/m`). Downward loads sit above the beam, upward loads (uplift, negative values) below it. Self-weight is included when it is switched on.
  - **Reactions** – an arrow and value at each support; a support in tension is red and marked hold-down. The header gives the total load and the sum of the reactions.
  - **Shear, moment and deflection** diagrams under the beam on the same x-axis, with the peak values and where they occur.
  - Tick boxes turn each of the five parts on or off. Moving the mouse along the beam gives x, V, M and δ at that point.
- The list has the unfactored **load cases** (wind per direction when Cross / Long are used), the **serviceability** cases (G + ψl·Q, G + ψs·Q, wind × SLS factor) and every active **combination** including its pattern variants (-span, -cant, -span1 …) and EQ, plus an **Envelope** of the strength combinations (max and min, as on the sheet chart).
- Deflection under a factored strength combination is drawn but labelled as not a serviceability value.
- The window uses the same engine and the same sheet inputs as the worksheet functions, so its values match the printed calc. It stays open beside Excel; **Refresh from sheet** re-reads the inputs after an edit.
- Add-in update only: no template change, and it works on existing sheets from v0.3.6 on. Nothing changes on the printout.

## v0.7.3 – universal columns
- **UCs now work**: all 13 UC sections (310UC158 to 100UC14.8) completed from Table 3.1-4(A) (tw, Ag, Zx, Sx, J), Grade 300 (fy 320 MPa for t < 11 mm, 300 for 11–17 mm, 280 over 17 mm, flange and web separately). Previously only mass, d, bf, tf, Ix, Iy and Iw were in the data, so no UC could be selected.
- Designations follow the current table: 310UC96.8, 250UC72.9, 200UC52.2, 200UC46.2, 150UC37.2, 150UC30.0, 150UC23.4, 100UC14.8 (were 310UC97, 250UC73 …). 250UC72.9 Iy corrected to 38.6 (was 38.8).
- Check: φMsx matches the tabulated Grade 300 values within 0.35% for all 13 (three non-compact: 310UC96.8, 250UC72.9, 150UC23.4).
- Add-in update only; the Section size dropdown picks the UCs up automatically.

## v0.7.2
- **Negative load values are allowed**: a negative G, Q, Wd or Wu acts the other way (positive = G, Q, Wd down, Wu up), e.g. an upward dead and live reaction where a cantilever beam is tied down. Previously any negative value stopped the whole sheet with #REF!. Reactions linked from another beam can now be negative too.
- Each case is still factored as a whole (1.35G, 1.2G, 0.9G …), so an upward G point load takes the same factor as the downward G UDL in each combination.
- Template note under Applied Loads updated. Updating the add-in alone fixes existing sheets.

## v0.7.1
- **Δws on the deflected-shape chart**: a dashed blue Δws curve (wind loads alone × the SLS factor) for the governing pattern, down or up and worst wind direction; uplift plots upward. With no wind loads it lies on zero.
- `OAR.DEFLECTIONS` takes a last argument `[windFactor]`; with it, a sixth column Δws. Without it the spill is the same five columns as before.
- Update both the add-in and the template.

## v0.7.0 – wind serviceability deflection
- **New check Δws (wind, serviceability)**: a sixth row in the Serviceability Criteria table, default L/150 and a **Factor** of 0.47 (Ws / Wu, the SLS-to-ULS wind conversion; edit it to suit the site). Δws = factor × the deflection under the wind loads in the loads table alone (no G, Q or self-weight): Wd + Wid acting down and Wu + Wiu acting up, the worse of the two shown as a magnitude. With Cross / Long wind directions each direction is checked on its own (untagged wind acts in every direction) and the worst reported, never the sum.
- Overhangs and two-span beams get Δws tip / Δws span 2 rows as for the other checks (tip L = 2 × overhang). The Design Summary has a new row "Wind – serviceability"; with no wind loads it reads 0 / OK.
- `OAR.SLS` takes a sixth criteria row and a new last argument `[windFactor]` (after `[mode]`): `OAR.SLS(…, ShearDefl, "", WindSLSFactor)`. Five criteria rows and no factor work as before, so existing sheets are unchanged; six rows need a factor > 0.
- The (off-print) Load Combination Library heading now lines up with Applied Loads.
- **Update both** the add-in and the template (an older add-in shows the version warning).

## v0.6.1
- **Clear inputs** (new beam): a green button beside the beam-location frame (not printed) and OAR > Clear inputs on the ribbon. After a confirmation it clears the loads table, the intermediate flange restraints and any αm / kl overrides, and resets the beam to a 5.0 m simply supported span; support A / B rows go back to F / F. The loads table's library lookups are restored so picking a library description still fills the row. Section, grade, combinations and deflection criteria are kept. Works on copied tabs (B2, B3 …) and v0.3+ sheets (the ribbon button); it can't be undone.

## v0.6.0 – RHS and SHS
- **Section types RHS and SHS** (cold-formed, Grades C350L0 = 350 and C450L0 = 450): 89 RHS and 90 SHS sizes from the OAR closed-section sheet (PROPERTIES tab). Mass = Ag × 7850 kg/m³; Iw = 0 (closed section). The Design Summary shows the grade as C350L0 / C450L0, and the grade cell's input message lists the options. Grade 300 etc. on an RHS gives a clear error.
- **Section capacity (Cl. 5.2):** flange = clear width between the webs (b − 2t)/t with the cold-formed limits λep 30, λey 40; web (d − 2t)/t with 82 / 115. Slender flanges use the effective-width section (compression flange effective over be = b λey/λ, Ze about the shifted neutral axis), which reproduces the catalogue C450L0 Zex for all 20 tabulated slender sizes within 0.5%.
- **Member capacity (Cl. 5.6):** unchanged method; Mo from Iy and J with Iw = 0. Checked against the closed-section sheet: 75x75x5 SHS C350L0, Le 2.7 m: φMsx 10.584, Mo 198.72, φMbx 10.584 kN·m.
- **Shear (Cl. 5.11):** both webs, Aw = 2(d − 2t)t, buckling on (d − 2t)/t, and the non-uniform shear stress of Cl. 5.11.3: Vv = 2Vu/(0.9 + f*vm/f*va) ≤ Vu, with the stress ratio from the elastic shear flow of the centreline section (about 1.1–1.25). The same Aw is used for shear deformation in deflections.
- **Full lateral restraint (Cl. 5.3.2.4):** an RHS / SHS segment no longer than ry(1800 + 1500βm)(b/d)(250/fy), taken with βm = −1, has φMb = φMsx (noted on the segment).
- **Checked against the ATM Design Capacity Tables for Structural Steel Hollow Sections (Aug 2013):** φMsx for all 203 x-axis rows (C350L0 and C450L0, RHS and SHS) within 1%; φVv within 0.6%; φMb (Table 5.3, αm = 1) for 969 values within 1.5% (968 within 1%); FLR lengths equal. Spot values are in the tests.

## v0.5.2
- The kl / kr factor box moves one column left (D–F) with shorter notes, so the notes fit inside the printed page.
- Fix: the full-span UDL totals under the loads table showed #### from 10 kN/m up; now 2 decimals and shrink to fit.
- **Add-in version check:** the template records the add-in version it was built with. If the installed add-in is older, the title block shows a red warning ("Add-in 0.4.1 is older than this template (0.5.2) – update the add-in and restart Excel") and the Design Summary status box shows UPDATE ADD-IN instead of PASS / FAIL, on screen and on the printout. "OAR Steel add-in not loaded" is now red too. OAR.VERSION recalculates on every open, so an old sheet shows the add-in actually in use.

## v0.5.1
- Fix: after printing (and on the next edit), blocks that were only partly hidden – e.g. the unused load rows under the used ones – stayed hidden. Rows are now checked one by one.
- Both OAR buttons report in the status bar what they did ("12 hidden rows shown", "no rows were hidden") or why they failed (e.g. a protected sheet); the message clears on the next edit.
- Fix: the deflected-shape and moment-envelope charts were cut short on printouts. The print tidy-up hides unused table rows, and the charts' data sits in the same rows further right, so Excel dropped those points; the charts now plot hidden rows too. (Existing sheets: right-click each chart > Select Data > Hidden and Empty Cells > tick "Show data in hidden rows and columns".)
- The template is now called **OAR - Steel Beam Design.xlsx** (was Steel Beam Design - Base.xlsx), in the release zip under Calc Templates. Delete the old file from the Calc Templates folder after extracting.

## v0.5.0 – two-span continuous beams
- **Support condition "Two-span continuous"**: supports A (x = 0), B (x = span 1) and C (x = span 1 + span 2). Span 2 is entered in the "Overhang (tip) / span 2" cell; the add-in takes `span` as three cells {span 1, overhang, span 2} (the sheet's `Geom` range is now three cells; one- and two-cell ranges still work, so existing sheets are unchanged).
- **Analysis:** the interior reaction comes from the flexibility method (release B, restore zero deflection there), so reactions, V, M and δ are exact closed forms, as for the simply supported and overhang cases. Checked against 3wL/8 – 10wL/8 – 3wL/8, M_B = −wL²/8, 9wL²/128 at 3L/8, δmax 0.00542 wL⁴/EI, the point-load case (13/32, 11/16, −3/32 P; 23PL³/1536EI) and the three-moment equation for unequal spans.
- **Pattern loading:** each combination with Q is also checked with Q on span 1 only (`-span1`) and span 2 only (`-span2`) in ULS, shear, envelope and reactions; the full pattern gives the largest hogging at B, one span loaded the largest span moment and the uplift at the far end.
- **ULS:** support B must be listed in the restraints table (F, P or C for both flanges); segments for both flanges end there. The hogging region over B is checked on the bottom flange with αm from the whole segment and a note that the moment reverses, as for the backspan of an overhang beam.
- **SLS:** the five checks for span 1, then span 2 ("… span 2", L = span 2), with Q on both spans and on each span alone, and Δ1kN at the middle of each span. The summary shows the worse span per case.
- **Reactions:** A, B and C. The per-case table is now one row per case and wind direction (rows for unused directions are blank and hidden on print), with columns A | B | C. Names: RxnL_ = A, RxnR_ = the right-end support (B, or C on two spans), new RxnB_ = support B.
- Restraints table: the row after B becomes support C (F, F) on a two-span beam. The combinations note explains the -span1 / -span2 variants.
- Summary: with equal spans the deflection rows report span 1 (span 2 only when it is worse); long pattern IDs shrink to fit the Combo column.
- OAR > Show all rows unhides every hidden row on the sheet (not only the print-tidy blocks).
- Not yet: two spans with an overhang, three or more spans (the engine analyses them but pattern loading is set up for two spans only).

## v0.4.1
- Fix: a blank Dir in the printed combinations (spilled by FILTER as 0) was read as a wind direction "0", giving "Wd 0" / "Wu 0" reaction rows; Dir is now read as text only and the 0 is hidden on the sheet.
- Print tidy-up: the hidden rows now come back as soon as the print or PDF export finishes (previously they stayed hidden until the next edit, so a blank load row couldn't be reached).
- Restraints table has 12 blank rows between A and B (was 5); unused rows are hidden on print.
- Clearer error for an L restraint on the overhang next to the free tip (an LU segment is not in Table 5.6.3(1)).
- Summary deflection rows describe the tip check when it governs (e.g. "Dead load – tip", "1 kN at the tip").
- Checked in Excel against B2 (6.0 m + 2.0 m overhang): reactions for ULS1, ULS2, ULS2-span, ULS2-cant and EQ equal RFEM C1–C5; overhang φMb 150.8 and backspan φMb 123.1 equal Space Gass; tip deflections equal the bending-only values.

## v0.4.0 – stage 3: backspan + overhang on the sheet
- **Support condition "Backspan + overhang"** with an "Overhang beyond support B" input. Supports at A (x = 0) and B (x = Span); the beam runs on to the tip. Load positions and the restraints table run to the tip; a Tip row (default U, U) appears in the restraints table when there is an overhang. Summary subtitle shows the overhang.
- The add-in functions take `span` as one cell, or two cells {backspan, overhang} (the sheet passes the `Geom` range).
- **Pattern loading:** every combination containing Q is also checked with Q on the backspan only (`-span`) and on the overhang only (`-cant`), in ULS, shear, envelope and reactions.
- **Equilibrium combination EQ** (Cl. 4.2.1): 0.9G on the backspan, 1.2G + 1.5Q on the overhang – used for reactions only. The reactions section states the EQ reaction at A and flags **HOLD-DOWN REQUIRED** when it is negative.
- **Serviceability with an overhang:** each case is checked between the supports (L = backspan) and at the tip (L = 2 × overhang, same ratios and caps), with Q on the whole beam, backspan only and overhang only; Δ1kN tip = 1 kN at the tip. The SLS table shows span rows then tip rows; the summary shows the worse of the two per case (`OAR.SLS(..., "governing")`).
- **C restraint code:** C on a row = that flange continuously restrained from the row to the next restraint on it (φMb = φMsx there); at a support C counts as F, elsewhere it ends the previous segment as L. Not allowed at the right end.
- Reactions are labelled A and B.

## v0.3.6
- **kl by load direction** (replaces the per-flange kl and the moment-reversal rule from v0.3.3): each segment takes kl from the direction of the load acting on it, as Space Gass does. A downward load on the top flange acts towards the shear centre and is destabilising (kl 1.4, free tip 2.0); an upward load (wind uplift) acts away from it (kl 1.0); a segment with no load within it takes kl 1.0. Factor box: "kl" and "kl free tip" rows are now load ↓ | load ↑ (defaults 1.4 | 1.0 and 2.0 | 1.0); kr and Continuous stay per flange. ULSDETAIL states the basis. The † mark is gone.
- **Free-tip αm (Table 5.6.2):** 1.25 only for a point load at the tip (within 5% of the overhang); distributed load or point loads along the overhang give 2.25. With a tip point load plus other load, 1.25 is adopted and the note gives a moment-weighted estimate (e.g. 1.69) to guide an override.
- L at a free (cantilever) tip is an error, as in Space Gass: use U, or F / P if the tip is restrained against twist.
- Benchmarked against Space Gass B4 (point load mid-overhang: αm 2.25, load factors 2.62 / 5.63) and B5 (uplift: kl 1.0, φMb 55.43, load factors 3.57 / 16.88).

## v0.3.5 – stage 2: cantilever segments
- **Free (U) tip** allowed at the end of an overhang (U anywhere else is an error). For a segment unrestrained at one end:
  - αm from **Table 5.6.2**: concentrated load on the segment → 1.25; distributed load only → 2.25 (a free tip carries no applied moment, so 0.25 does not arise). The basis is shown in ULSDETAIL and the note; the αm override still applies.
  - kl from a new **"kl free tip"** row in the factor box (default 2.0 top and bottom, Table 5.6.3(2)); the per-segment kl override still applies.
  - kt from Table 5.6.3(1) (FU = 1.0, PU = 1 + …), Le to the tip.
- Benchmarked against Space Gass 12.28 (B2, C2): overhang FU – kl 2.0, Le 4.0 m, αm 1.25, Mo 205.16, αs 0.54, φMb 150.78, load factor 3.49; backspan FF – φMb 123.09, load factor 2.85. (RFEM 6 used αm = 0.25 for the same overhang; Space Gass and Table 5.6.2 give 1.25.)
- The sheet itself is still simply supported: overhang geometry, pattern loading and tip deflection are stage 3.

## v0.3.4
- **kl override per segment:** restraints table has kl top → and kl bot. → columns, like αm. A value applies to that flange's segment from the row to the next restraint on that flange and replaces both the factor-box kl and the moment-reversal rule. Flagged * in the ULS table; ULSDETAIL shows "override". Must be > 0 and ≤ 3.0; an override on a row where that flange is unrestrained, or at the right end, is an error.

## v0.3.3
- **kl in segments where the moment reverses:** the higher of the top- and bottom-flange kl is used (e.g. 1.4 for a bottom-flange segment that also sags under top-flange load), because the load is destabilising where the other flange is in compression. Such segments are marked † in the ULS table, and the note in `OAR.ULSDETAIL` states the kl used. Purely sagging or hogging segments are unchanged.
- Matches RFEM 6 (benchmark B2, C2, bottom flange 0–6 m): Le 8.40 m, Mo 66.49, αs 0.231. RFEM's αm is 1% higher (2.427 vs 2.404) because it interpolates the quarter-point moments.

## v0.3.2
- **Shear deformation option** for deflections: Geometry "Include shear deformation in deflections" (Yes/No, default No). Adds δs from V/(G·As) with As = clear web (d − 2tf)·tw, G = 80 000 MPa. Applies to the SLS checks and the deflected-shape chart; `OAR.SLS`, `OAR.DEFLECTIONS` and `OAR.DIAGRAM` take an optional last argument `shearDefl`.
- Checked against RFEM 6 (benchmark B2, backspan + overhang, which includes shear deformation by default): all tip and backspan deflections agree to RFEM's 0.1 mm; reactions and support moments agree to 0.01.

## v0.3.1
- **Compression flange found per segment from the moment sign.** Every combination now checks the top flange's segments wherever the moment sags and the bottom flange's segments wherever it hogs, each with its own restraints, kl and kr. The Crit. flange input is gone (the library and printed combinations show the Group instead). M* for a segment is the largest moment compressing that flange; αm still uses the whole segment's moment diagram, and a segment where the moment reverses is noted.
- Analysis generalised to two simple supports anywhere on the beam (overhangs), with exact deflections by double integration of M/EI (Macaulay). Simply supported results are unchanged – all existing benchmarks (DCT Ex 1 and 2, Blockpad, VBA PUDL) pass as before. The sheet itself is still simply supported; the overhang inputs and cantilever rules follow in the next stages.
- Summary rows read "Bending – top flange (sagging)" and "Bending – bottom flange (hogging)"; the bottom row greys out when nothing hogs the beam.
- ULS table: "Flange · ends" column (e.g. "Top FL", "Bottom FF").

## v0.3.0
- **New loads table layout:** one row per load position with a column per case – `Type | Trib | Description | G | Q | Wd | Wu | Start | End | Dir`. With a Trib the case values are pressures (kPa, load = trib × value); with a blank Trib they are direct kN/m (Point: kN). Cells show their unit (kPa / kN/m / kN).
- Internal wind pressure is entered as its own row: −cpi in Wd, +cpi in Wu. The Wid / Wiu cases are gone from new sheets; combinations are G | Q | Wd | Wu | Dir (ULS4 = 1.2G + ψcQ + Wd, ULS5 = 0.9G + Wu, plus the Cross / Long versions).
- Load library lists assemblies with a value per case column; picking a Description fills the row (type over to change).
- Support reactions table: G, Q, Wd, Wu (no Dir / Cross / Long). A Point row with blank Trib and `='B1'!RxnR_G` etc. in each case column transfers all cases in one row.
- A row with values but no Type is an error (it would otherwise be hidden by the print tidy-up).
- Older calc sheets (v0.2 one-case-per-row layout, Wid / Wiu combinations) still calculate unchanged – the add-in reads either layout.

## v0.2.8
- Wind directions: new **Dir** column (Cross / Long) on the loads table and the combination library. A wind load with a Dir acts only in combinations with the same Dir; a wind load without one acts in every direction. Crosswind zones are entered as PUDL rows tagged Cross.
- Library has ULS4C / ULS5C (Cross) and ULS4L / ULS5L (Long) alongside ULS4 / ULS5; the Dir rows switch on automatically once any wind load has a Dir, and the undivided ones switch off.
- A wind combination without a Dir is refused (#OAR!) when the wind loads it would pick up are split by direction, so directions can never be added together.
- Support reactions: wind cases per direction (No Dir / Cross / Long) with transfer names such as `RxnR_Wu_Cross`. `OAR.REACTIONS` lists e.g. "Wu Cross"; `OAR.DIAGRAM` accepts it as an ID.
- Sheet layout gains a narrow column K (Dir); Description column slightly narrower. Older calc sheets without Dir columns still calculate as before.
- No change to gravity checks.

## v0.2.7
- Release is a single zip laid out like `X:\Programs\Spreadsheets` (Add-Ins\OAR Steel, Releases archive, Calc Templates); template keeps its proper name.
- Print tidy-up: printing or saving as PDF hides the unused rows in the combinations, loads, restraints, ULS, shear and reactions blocks, so the printout has no gaps. The rows come back on your next edit to the sheet. New **OAR** ribbon tab: *Tidy for print* (preview) and *Show all rows*. Template marks the blocks with `OAR_Flex_…` names.
- No calculation changes.

## v0.2.6
- Install script reads the release folder `X:\Programs\Spreadsheets\Add-Ins\OAR Steel` (or `\\LOA-TrueNAS\Data\...`, whichever is reachable). No calculation changes.

## v0.2.5
- Continuous restraint option per flange (factor box, "Continuous" Yes/No): critical flange continuously restrained gives φMb = φMsx over the full span.
- Restraints table starts with the two supports and five blank rows for internal restraints.
- Add-in version printed on the calc sheet.
- Automatic build, test and release on GitHub; staff install/update script (`Install-OARSteel.cmd`).

## v0.2.4
- αm override split into αm top and αm bottom columns; each applies to that flange's segment from the row to the next restraint.
- An override that would be ignored (right support, or flange unrestrained at that row) is now an error.

## v0.2.3
- Bending moment envelope full width; shear diagram removed. `OAR.LOADDIAGRAM` added (not used on the sheet).
- Charts read fixed data blocks so Excel cannot regroup the series.
- Load library with case-filtered descriptions; pressure and load columns auto-fill on new rows.

## v0.2.2
- `OAR.SECTIONLIST`; Section size dropdown filtered by type (falls back to the full list if the add-in is not loaded); section properties wired.

## v0.2.1
- Input errors name the argument and the cell within the range.

## v0.2.0
- Segment builder from the restraints table (kt Table 5.6.3(1), kl/kr per flange, αm Cl. 5.6.1.1(a)(iii) with override), `OAR.ULS`, `OAR.ULSDETAIL`, `OAR.GOVERNING`, `OAR.SHEAR`, `OAR.ENVELOPE`, `OAR.DEFLECTIONS`.
- Benchmarks: DCT Vol 1 Examples 1 and 2 through the segment builder, Blockpad UDL αm 1.166.

## v0.1.x
- Section data, Cl. 5.2 section capacity, φMb, φVv, beam analysis (UDL / PUDL / point), deflection checks, loads / combinations input parsing.
- Benchmarks: DCT φMb/φMsx/φVv, tabulated φMsx for all UB/PFC, Blockpad deflections, VBA PUDL deflection.
