/// Print tidy-up: hides the unused rows of variable-length blocks (combinations, loads, restraints,
/// ULS / shear / reaction spills) when a sheet is printed or saved as PDF, so the printout has no gaps.
///
/// A block is a sheet-scoped name starting "OAR_Flex" that refers to one column of key cells
/// (e.g. the ID column of the combinations spill). A row whose key cell shows nothing is hidden.
/// The rows come back as soon as the print or PDF export finishes (queued until Excel is idle),
/// on the next edit to that sheet, or with OAR > Show all rows.
namespace OAR.Steel.Excel

open System
open System.Runtime.InteropServices
open ExcelDna.Integration
open ExcelDna.Integration.CustomUI
open Microsoft.Office.Interop.Excel

module Layout =

    let private prefix = "OAR_Flex"

    let private flexRanges (ws: Worksheet) : Range list =
        [ for o in (ws.Names :> Collections.IEnumerable) do
              let n = o :?> Name
              let shortName =
                  let s = n.Name
                  let i = s.LastIndexOf '!'
                  if i >= 0 then s.Substring(i + 1) else s
              if shortName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) then
                  let rng =
                      try
                          Some n.RefersToRange
                      with _ ->
                          None
                  match rng with
                  | Some r when not (isNull r) -> yield r
                  | _ -> () ]

    let private isBlank (c: Range) =
        match c.Text with
        | :? string as s -> s.Trim() = ""
        | null -> true
        | _ -> false

    // ---------- fitted tables: show the rows in use plus a couple of spare ones ----------

    /// Tables that size themselves to their rows in use: sheet names OAR_Fit* (the RFEM tab's restraints
    /// table, B49:J88), or B49:J88 on an RFEM tab made before the name was added
    let private fitRanges (ws: Worksheet) : Range list =
        let named =
            [ for o in (ws.Names :> Collections.IEnumerable) do
                  let n = o :?> Name
                  let s = n.Name
                  let shortName = (let i = s.LastIndexOf '!' in if i >= 0 then s.Substring(i + 1) else s)
                  if shortName.StartsWith("OAR_Fit", StringComparison.OrdinalIgnoreCase) then
                      match (try Some n.RefersToRange with _ -> None) with
                      | Some r when not (isNull r) -> yield r
                      | _ -> () ]
        if not named.IsEmpty then named
        elif ReviewWindow.isRfemSheet ws then [ ws.Range("B49:J88", Type.Missing) ]
        else []

    /// Show the rows of a fitted table down to its last row in use plus `spare` empty ones (at least
    /// `minimum` rows), hide the rest. Only touches the sheet when a row has to change, because setting
    /// Hidden clears Excel's undo list (this runs on every edit).
    let private fitBlock (ws: Worksheet) (spare: int) (minimum: int) (rng: Range) =
        let n = rng.Rows.Count
        let used =
            match rng.Value2 with
            | :? (obj[,]) as v ->
                let r0, c0 = v.GetLowerBound 0, v.GetLowerBound 1
                let blank (o: obj) =
                    match o with
                    | null -> true
                    | :? string as t -> t.Trim() = ""
                    | _ -> false
                [ for i in 0 .. n - 1 do
                      if not (Seq.forall (fun j -> blank v.[r0 + i, c0 + j]) [ 0 .. v.GetLength 1 - 1 ]) then yield i + 1 ]
                |> List.fold max 0
            | null -> 0
            | _ -> 1
        let keep = min n (max (used + spare) minimum)
        let row (i: int) = (rng.Rows.Item(i, Type.Missing) :?> Range).EntireRow
        let hidden (i: int) =
            match (row i).Hidden with
            | :? bool as h -> h
            | _ -> false
        if [ 1 .. n ] |> List.exists (fun i -> hidden i <> (i > keep)) then
            if keep >= 1 then ws.Range(rng.Rows.Item(1, Type.Missing), rng.Rows.Item(keep, Type.Missing)).EntireRow.Hidden <- box false
            if keep < n then ws.Range(rng.Rows.Item(keep + 1, Type.Missing), rng.Rows.Item(n, Type.Missing)).EntireRow.Hidden <- box true

    /// Size the sheet's fitted tables for working on: rows in use plus 2 spare
    let fitSheet (ws: Worksheet) =
        for rng in fitRanges ws do
            try
                fitBlock ws 2 4 rng
            with _ ->
                ()

    /// Hide the empty rows of every flex block on the sheet, and the empty rows of fitted tables
    let tidySheet (ws: Worksheet) =
        for rng in flexRanges ws do
            for o in (rng.Cells :> Collections.IEnumerable) do
                let c = o :?> Range
                if isBlank c then c.EntireRow.Hidden <- box true
        for rng in fitRanges ws do
            try
                fitBlock ws 0 0 rng
            with _ ->
                ()

    /// Unhide flex rows on the sheet (only touches the sheet if something is hidden)
    let restoreSheet (ws: Worksheet) =
        for rng in flexRanges ws do
            // one block failing (e.g. a name left pointing at #REF!) must not stop the others coming back
            try
                // check row by row: Hidden on a multi-row range does not reliably report a mix of hidden
                // and shown rows, which left partly hidden blocks hidden. Only touch the sheet when a row
                // is actually hidden, because setting Hidden clears Excel's undo list (this runs on every edit).
                let anyHidden =
                    (rng.Rows :> Collections.IEnumerable)
                    |> Seq.cast<obj>
                    |> Seq.exists (fun o ->
                        match (o :?> Range).EntireRow.Hidden with
                        | :? bool as h -> h
                        | _ -> false)
                if anyHidden then rng.EntireRow.Hidden <- box false
            with _ ->
                ()
        // fitted tables go back to rows in use plus spares (not all 40)
        fitSheet ws

    /// Hidden rows in the sheet's used range
    let hiddenRowCount (ws: Worksheet) =
        let mutable n = 0
        for o in (ws.UsedRange.Rows :> Collections.IEnumerable) do
            match (o :?> Range).EntireRow.Hidden with
            | :? bool as h when h -> n <- n + 1
            | _ -> ()
        n

    /// Show every hidden row in the sheet's used range (OAR > Show all rows), whatever hid it.
    /// Returns how many rows were hidden before.
    let showAllRows (ws: Worksheet) =
        let n = hiddenRowCount ws
        ws.UsedRange.EntireRow.Hidden <- box false
        n

    let private worksheets (wb: Workbook) =
        [ for o in (wb.Worksheets :> Collections.IEnumerable) do
              match o with
              | :? Worksheet as ws -> yield ws
              | _ -> () ]

    let safely f =
        try
            f ()
        with _ ->
            ()

    let tidyWorkbook (wb: Workbook) =
        for ws in worksheets wb do
            safely (fun () -> tidySheet ws)

    let private app () =
        ExcelDnaUtil.Application :?> Application

    // the ribbon buttons always say what they did in the status bar, so a button that seems to do
    // nothing can be told apart from one that never ran; the message clears on the next edit
    let mutable private statusSet = false

    let private status (a: Application) (msg: string) =
        a.StatusBar <- box ("OAR: " + msg)
        statusSet <- true

    let clearStatus () =
        if statusSet then
            statusSet <- false
            try
                (app ()).StatusBar <- box false
            with _ ->
                ()

    let private onActiveWorksheet (what: string) (f: Worksheet -> string) =
        let a = app ()
        try
            match a.ActiveSheet with
            | :? Worksheet as ws ->
                try
                    status a (f ws)
                with e ->
                    // say why instead of failing silently (most often a protected sheet)
                    let why = if ws.ProtectContents then "the sheet is protected – unprotect it first" else e.Message
                    status a (what + " failed: " + why)
            | _ -> status a (what + ": the active sheet is not a worksheet")
        with e ->
            status a (what + " failed: " + e.Message)

    let tidyActiveSheet () =
        onActiveWorksheet "Tidy for print" (fun ws ->
            let before = hiddenRowCount ws
            let pictures = ReviewWindow.refreshPictures [ ws ]
            tidySheet ws
            sprintf "Tidy for print – %d unused rows hidden%s" (hiddenRowCount ws - before) (if pictures > 0 then ", graphics redrawn" else ""))

    let restoreActiveSheet () =
        onActiveWorksheet "Show all rows" (fun ws ->
            let n = showAllRows ws
            if n = 0 then "Show all rows – no rows were hidden on this sheet"
            else sprintf "Show all rows – %d hidden rows shown" n)

    // ---------- Clear inputs (start a fresh beam on this sheet) ----------

    let private listObjects (ws: Worksheet) =
        [ for o in (ws.ListObjects :> Collections.IEnumerable) -> o :?> ListObject ]

    /// The sheet's table whose name starts with the prefix (copied tabs rename Loads_B1 to Loads_B13 etc.)
    let private table (ws: Worksheet) (prefix: string) =
        listObjects ws |> List.tryFind (fun lo -> lo.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))

    let private column (lo: ListObject) (header: string) : Range option =
        [ for o in (lo.ListColumns :> Collections.IEnumerable) -> o :?> ListColumn ]
        |> List.tryFind (fun c -> c.Name.Trim() = header)
        |> Option.bind (fun c -> if isNull c.DataBodyRange then None else Some c.DataBodyRange)

    let private formulaText (c: Range) =
        match c.Formula with
        | :? string as s -> s
        | _ -> ""

    let private hasName (ws: Worksheet) (n: string) =
        [ for o in (ws.Names :> Collections.IEnumerable) -> (o :?> Name).Name ]
        |> List.exists (fun full -> full.EndsWith("!" + n, StringComparison.OrdinalIgnoreCase) || full = n)

    /// Reset the active steel beam sheet: no loads, supports only in the restraints table (no intermediate restraints,
    /// no αm / kl overrides), 5.0 m simply supported. Section, grade, combinations and criteria are kept.
    let clearInputs (ws: Worksheet) =
        // geometry
        ws.Range("Span", Type.Missing).Value2 <- box 5000.0
        ws.Range("Support", Type.Missing).Value2 <- box "Simply supported"
        if hasName ws "OverhangIn" then ws.Range("OverhangIn", Type.Missing).Value2 <- box 0.0
        // loads: every row blank; the case columns get the library lookup back, so typing a library description fills them
        match table ws "Loads_" with
        | Some lo when not (isNull lo.DataBodyRange) ->
            lo.DataBodyRange.ClearContents() |> ignore
            match table ws "LoadLib_" with
            | Some lib ->
                for case in [ "G"; "Q"; "Wd"; "Wu" ] do
                    match column lo case with
                    | Some col ->
                        let m = sprintf "MATCH(%s[[#This Row],[Description]],%s[Description],0)" lo.Name lib.Name
                        col.Formula <-
                            box (sprintf "=IFERROR(IF(INDEX(%s[%s],%s)=\"\",\"\",INDEX(%s[%s],%s)),\"\")" lib.Name case m lib.Name case m)
                    | None -> ()
            | None -> ()
        | _ -> ()
        // restraints: keep support A, support B and the tip / support C row; clear everything else
        match table ws "Restraints_" with
        | Some lo when not (isNull lo.DataBodyRange) ->
            let body = lo.DataBodyRange
            let headers = [ for o in (lo.ListColumns :> Collections.IEnumerable) -> (o :?> ListColumn).Name.Trim() ]
            let col (h: string) = headers |> List.tryFindIndex (fun x -> x = h) |> Option.map (fun i -> i + 1)
            let set (row: int) (h: string) (v: obj) =
                match col h with
                | Some c -> (body.Cells.[row, c] :?> Range).Value2 <- v
                | None -> ()
            let overrides = headers |> List.filter (fun h -> h.StartsWith "αm" || h.StartsWith "kl")
            let tipCodes = if hasName ws "Span2" then "=IF(Overhang>0,\"U\",IF(Span2>0,\"F\",\"\"))" else "=IF(Overhang>0,\"U\",\"\")"
            for r in 1 .. body.Rows.Count do
                let x = formulaText (body.Cells.[r, 1] :?> Range)
                if x = "=0" then
                    set r "Ref" (box "A"); set r "Restraint provided by" (box "Left support – cleat")
                    set r "Top flange" (box "F"); set r "Bottom fl." (box "F")
                    for h in overrides do set r h null
                elif x = "=Span" then
                    set r "Ref" (box "B"); set r "Restraint provided by" (box "Support – cleat")
                    set r "Top flange" (box "F"); set r "Bottom fl." (box "F")
                    for h in overrides do set r h null
                elif x.StartsWith("=IF(Overhang", StringComparison.OrdinalIgnoreCase) then
                    for h in [ "Top flange"; "Bottom fl." ] do
                        match col h with
                        | Some c -> (body.Cells.[r, c] :?> Range).Formula <- box tipCodes
                        | None -> ()
                    for h in overrides do set r h null
                else
                    ws.Range(body.Cells.[r, 1], body.Cells.[r, body.Columns.Count]).ClearContents() |> ignore
        | _ -> ()

    let clearActiveSheetInputs () =
        let a = app ()
        match a.ActiveSheet with
        | :? Worksheet as ws when hasName ws "Span" && (table ws "Loads_" |> Option.bind (fun lo -> column lo "G")).IsSome ->
            let msg =
                sprintf "Start a fresh beam on sheet '%s'?\n\nThis clears the loads table and the intermediate flange restraints (and any αm / kl overrides), and resets the beam to a 5.0 m simply supported span. Section, grade, combinations and deflection criteria are kept.\n\nThis can't be undone." ws.Name
            let answer =
                System.Windows.Forms.MessageBox.Show(msg, "OAR Steel – Clear inputs", System.Windows.Forms.MessageBoxButtons.OKCancel, System.Windows.Forms.MessageBoxIcon.Warning)
            if answer = System.Windows.Forms.DialogResult.OK then
                try
                    clearInputs ws
                    status a "Clear inputs – loads and intermediate restraints cleared; 5.0 m simply supported"
                with e ->
                    let why = if ws.ProtectContents then "the sheet is protected – unprotect it first" else e.Message
                    status a ("Clear inputs failed: " + why)
        | _ -> status a "Clear inputs: the active sheet is not an OAR steel beam sheet (v0.3 or later)"

    /// OAR > View graphics: the load / reaction / diagram window for the active beam sheet
    let reviewActiveSheet () =
        let a = app ()
        try
            match a.ActiveSheet with
            | :? Worksheet as ws ->
                ReviewWindow.show a.Hwnd ws
                status a "View graphics – window opened (Refresh from sheet re-reads the inputs)"
            | _ -> status a "View graphics: the active sheet is not a worksheet"
        with e ->
            status a ("View graphics failed: " + e.Message)

    /// OAR > Subdivide: fill the active RFEM tab's restraints table (B49:J88) with n − 1 equally spaced
    /// restraints, as a starting point to edit. The unit length comes from the tab (H33, m).
    let subdivideRestraints () =
        let a = app ()
        match a.ActiveSheet with
        | :? Worksheet as ws when ReviewWindow.isRfemSheet ws ->
            let length =
                match ws.Range("H33", Type.Missing).Value2 with
                | :? float as v when v > 0.0 -> v * 1000.0
                | _ -> nan
            if Double.IsNaN length then
                System.Windows.Forms.MessageBox.Show("Pick the design unit (E30) first – the length comes from the RFEM import.", "OAR Steel – Subdivide") |> ignore
            else
                match SubdivideDialog.ask length with
                | None -> ()
                | Some c ->
                    try
                        let rng = ws.Range("B49:J88", Type.Missing)
                        let formulas = rng.Formula :?> obj[,]
                        let values = rng.Value2 :?> obj[,]
                        let r0, c0 = formulas.GetLowerBound 0, formulas.GetLowerBound 1
                        let nRows, nCols = formulas.GetLength 0, formulas.GetLength 1
                        let rows =
                            [ for i in 0 .. nRows - 1 do
                                  let x =
                                      match values.[values.GetLowerBound 0 + i, values.GetLowerBound 1] with
                                      | :? float as v -> Some v
                                      | _ -> None
                                  let cs = Array.init nCols (fun j -> match formulas.[r0 + i, c0 + j] with null -> "" | o -> string o)
                                  yield x, cs ]
                        let table = OAR.Steel.Inputs.subdivideTable length c.N c.Top c.Bottom c.ProvidedBy c.Replace rows
                        let out = Array2D.init nRows nCols (fun i j -> box table.[i].[j])
                        rng.Formula <- box out
                        status a (sprintf "Subdivide – %d equal segments: %d restraints at %.0f mm centres added to the table" c.N (c.N - 1) (length / float c.N))
                    with e ->
                        let why = if ws.ProtectContents then "the sheet is protected – unprotect it first" else e.Message
                        status a ("Subdivide failed: " + why)
                        System.Windows.Forms.MessageBox.Show("Subdivide failed:\n\n" + why, "OAR Steel") |> ignore
        | _ -> status a "Subdivide: the active sheet is not an OAR RFEM steel member tab"

    /// OAR > Import from RFEM: read the active RFEM 6 model into this workbook's RFEM Data sheet
    let importRfem () =
        let a = app ()
        try
            let msg = RfemLink.importToActiveWorkbook a (fun s -> status a s)
            status a msg
        with e ->
            status a ("Import from RFEM failed: " + e.Message)
            System.Windows.Forms.MessageBox.Show("Import from RFEM failed:\n\n" + e.Message, "OAR Steel") |> ignore

    [<ExcelCommand(Name = "OAR.ImportRfem", Description = "Read the active RFEM 6 model (members, member sets, combinations, forces, deflections) into this workbook")>]
    let importRfemCommand () = importRfem ()

    [<ExcelCommand(Name = "OAR.ReviewLoads", Description = "Open the load review window for the active steel beam sheet")>]
    let reviewLoadsCommand () = reviewActiveSheet ()

    /// Macro behind the on-sheet "Clear inputs" button (and available as a command)
    [<ExcelCommand(Name = "OAR.ClearInputs", Description = "Clear the loads and intermediate restraints and reset to a 5 m simply supported beam")>]
    let clearInputsCommand () = clearActiveSheetInputs ()

    // keep the Application object alive so its event connections are not collected
    let mutable private hooked: Application = null

    let restoreWorkbook (wb: Workbook) =
        for ws in worksheets wb do
            safely (fun () -> restoreSheet ws)

    // Excel has no AfterPrint event: a macro queued from BeforePrint runs once Excel is idle again,
    // i.e. after the print / PDF export has finished, so the hidden rows never outlive the printout.
    let private onBeforePrint (wb: Workbook) =
        safely (fun () -> ReviewWindow.refreshPictures (worksheets wb) |> ignore)
        safely (fun () -> tidyWorkbook wb)
        safely (fun () -> ExcelAsyncUtil.QueueAsMacro(ExcelAction(fun () -> restoreWorkbook wb)))

    let private onSheetChange (sh: obj) =
        clearStatus ()
        // an open View graphics window follows the edit (any sheet: a linked reaction may sit on another tab)
        safely ReviewWindow.sheetChanged
        match sh with
        | :? Worksheet as ws -> safely (fun () -> restoreSheet ws)
        | _ -> ()

    let hook () =
        if isNull hooked then
            let a = app ()
            a.add_WorkbookBeforePrint(AppEvents_WorkbookBeforePrintEventHandler(fun wb _cancel -> onBeforePrint wb))
            a.add_SheetChange(AppEvents_SheetChangeEventHandler(fun sh _target -> onSheetChange sh))
            // an open View graphics window follows the beam tab in front
            a.add_SheetActivate(
                AppEvents_SheetActivateEventHandler(fun sh ->
                    safely (fun () -> ReviewWindow.sheetActivated sh)
                    match sh with
                    | :? Worksheet as ws -> safely (fun () -> fitSheet ws)
                    | _ -> ())
            )
            a.add_WorkbookActivate(
                AppEvents_WorkbookActivateEventHandler(fun wb -> safely (fun () -> ReviewWindow.sheetActivated wb.ActiveSheet))
            )
            hooked <- a

type AddIn() =
    interface IExcelAddIn with
        member _.AutoOpen() =
            ExcelAsyncUtil.QueueAsMacro(ExcelAction(fun () -> Layout.safely Layout.hook))

        member _.AutoClose() = ()

/// OAR tab: preview the tidy layout before printing, or bring the hidden rows back.
/// The tab uses the shared idQ "oar:OarTab" (namespace "OAR.Engineers"), so OAR Steel, Timber, Concrete and
/// Project all put their groups on one "OAR" tab.
[<ComVisible(true)>]
type Ribbon() =
    inherit ExcelRibbon()

    override _.GetCustomUI(_ribbonId: string) =
        """<customUI xmlns="http://schemas.microsoft.com/office/2009/07/customui" xmlns:oar="OAR.Engineers">
  <ribbon>
    <tabs>
      <tab idQ="oar:OarTab" label="OAR">
        <group id="oarSteelGroup" label="Steel beam">
          <button id="oarTidy" label="Tidy for print" onAction="OnTidy"
                  screentip="Hide unused rows in the combination, load, restraint and result tables on this sheet. Printing does this automatically and shows the rows again afterwards." />
          <button id="oarShowAll" label="Show all rows" onAction="OnShowAll"
                  screentip="Unhide every hidden row on this sheet." />
          <button id="oarReview" label="View graphics" onAction="OnReview"
                  screentip="Draw the beam with the loads of any load case or factored combination, the support reactions, and the shear, moment and deflection diagrams." />
          <separator id="oarSep1" />
          <button id="oarClear" label="Clear inputs" onAction="OnClear"
                  screentip="Start a fresh beam: clear the loads and intermediate restraints and reset to a 5 m simply supported span (asks first)." />
        </group>
        <group id="oarRfemGroup" label="RFEM">
          <button id="oarImportRfem" label="Import from RFEM" onAction="OnImportRfem"
                  screentip="Read the active RFEM 6 model into this workbook: members, member sets, ULS / SLS combinations, member forces and deflections. RFEM must be open with its WebService server running. Re-run after any change in RFEM; the restraints on the RFEM tabs are kept." />
          <button id="oarSubdivide" label="Subdivide" onAction="OnSubdivide"
                  screentip="Fill this RFEM tab's restraints table with equally spaced restraints (e.g. 6 segments = 5 fly braces at L/6), as a starting point to edit. End rows are kept." />
        </group>
      </tab>
    </tabs>
  </ribbon>
</customUI>"""

    member _.OnTidy(_control: IRibbonControl) = Layout.tidyActiveSheet ()
    member _.OnShowAll(_control: IRibbonControl) = Layout.restoreActiveSheet ()
    member _.OnClear(_control: IRibbonControl) = Layout.clearActiveSheetInputs ()
    member _.OnReview(_control: IRibbonControl) = Layout.reviewActiveSheet ()
    member _.OnImportRfem(_control: IRibbonControl) = Layout.importRfem ()
    member _.OnSubdivide(_control: IRibbonControl) = Layout.subdivideRestraints ()
