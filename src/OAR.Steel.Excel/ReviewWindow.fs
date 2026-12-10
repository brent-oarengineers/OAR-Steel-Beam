/// OAR > View graphics: a window that draws the beam with the loads of any load case or combination
/// (factored), the support reactions, and the shear, moment and deflection diagrams.
///
/// All the engineering and the picture itself come from OAR.Steel.Core (Review module). This file only
/// reads the active sheet's inputs and paints the picture, so the window shows what the sheet calculates.
namespace OAR.Steel.Excel

open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Windows.Forms
open ExcelDna.Integration
open OAR.Steel

/// What goes in the header of a printed review page, and where a PDF is saved by default
type PageInfo =
    { Job: string
      Project: string
      By: string
      Date: string
      BeamRef: string
      Folder: string }

/// Reading the inputs of a steel beam sheet through the Excel object model
module private SheetInputs =

    type XlSheet = Microsoft.Office.Interop.Excel.Worksheet
    type XlRange = Microsoft.Office.Interop.Excel.Range

    /// A value read through the object model, in the shape the worksheet functions get from Excel-DNA:
    /// empty cells as ExcelEmpty, error cells as ExcelError, ranges as zero-based arrays
    let private norm (v: obj) : obj =
        let one (o: obj) : obj =
            match o with
            | null -> box ExcelEmpty.Value
            | :? int -> box ExcelError.ExcelErrorValue // error cells arrive as an Int32 code
            | :? decimal as d -> box (float d)
            | :? DateTime as d -> box (d.ToOADate())
            | other -> other
        match v with
        | :? (obj[,]) as a ->
            let b0, b1 = a.GetLowerBound 0, a.GetLowerBound 1
            box (Array2D.init (a.GetLength 0) (a.GetLength 1) (fun i j -> one (a.GetValue(i + b0, j + b1))))
        | other -> one other

    let private tryRange (ws: XlSheet) (name: string) : XlRange option =
        try
            match ws.Range(name, Type.Missing) with
            | null -> None
            | r -> Some r
        with _ ->
            None

    let private missing = box ExcelMissing.Value

    /// Value of a named cell or range on the sheet; ExcelMissing when the name is not there (older layouts)
    let private value (ws: XlSheet) (name: string) : obj =
        match tryRange ws name with
        | Some r -> norm r.Value2
        | None -> missing

    let private text (o: obj) =
        match o with
        | :? string as s -> s
        | :? float as v -> v.ToString(Globalization.CultureInfo.InvariantCulture)
        | _ -> ""

    /// The loads table, columns Type to Dir (the whole table on layouts without those headers)
    let private loads (ws: XlSheet) : obj =
        let lo =
            match tryRange ws "OAR_Flex_Loads" with
            | Some r -> r.ListObject
            | None -> null
        if isNull lo || isNull lo.DataBodyRange then failwith "the loads table was not found on this sheet"
        let body = norm lo.DataBodyRange.Value2
        let headers =
            match norm lo.HeaderRowRange.Value2 with
            | :? (obj[,]) as h -> [ for j in 0 .. Array2D.length2 h - 1 -> (text h.[0, j]).Trim() ]
            | h -> [ (text h).Trim() ]
        match body, List.tryFindIndex (fun h -> h = "Type") headers, List.tryFindIndex (fun h -> h = "Dir") headers with
        | (:? (obj[,]) as a), Some i0, Some i1 when i1 > i0 && i1 < Array2D.length2 a ->
            box (Array2D.init (Array2D.length1 a) (i1 - i0 + 1) (fun i j -> a.[i, j + i0]))
        | _ -> body

    /// The flange restraints table (every column); ExcelMissing when the sheet has none
    let private restraints (ws: XlSheet) : obj =
        match tryRange ws "OAR_Flex_Restraints" with
        | Some r when not (isNull r.ListObject) && not (isNull r.ListObject.DataBodyRange) -> norm r.ListObject.DataBodyRange.Value2
        | _ -> missing

    /// The Serviceability Criteria limits: the span ratio and max mm columns of the DeflCriteria block
    /// (case | description | – | ratio | max mm | factor); ExcelMissing when the sheet has none
    let private criteria (ws: XlSheet) : obj =
        match value ws "DeflCriteria" with
        | :? (obj[,]) as a when Array2D.length2 a >= 5 -> box (Array2D.init (Array2D.length1 a) 2 (fun i j -> a.[i, j + 3]))
        | _ -> missing

    /// The k factors box (kl / kr / continuous / kl free tip, top and bottom) from its named cells;
    /// ExcelMissing on layouts without it
    let private kFactors (ws: XlSheet) : obj =
        let rows = [ "kl"; "kr"; "Cont"; "klTip" ] |> List.filter (fun n -> (tryRange ws (n + "_Top")).IsSome)
        if rows.Length < 2 then
            missing
        else
            box (Array2D.init rows.Length 2 (fun i j -> value ws (rows.[i] + (if j = 0 then "_Top" else "_Bot"))))

    /// The active combinations: the spilled range that starts at the first cell of the combinations block
    let private combos (ws: XlSheet) : obj =
        match tryRange ws "OAR_Flex_Combos" with
        | None -> failwith "the combinations table was not found on this sheet"
        | Some flex ->
            let anchor = flex.Cells.[1, 1] :?> XlRange
            let spill =
                try
                    // not in the Excel 2013 object model the add-in is built against, so asked for by name
                    match anchor.GetType().InvokeMember("SpillingToRange", System.Reflection.BindingFlags.GetProperty, null, anchor, null) with
                    | :? XlRange as r -> Some r
                    | _ -> None
                with _ ->
                    None
            match spill with
            | Some r -> norm r.Value2
            | None ->
                let first = text (norm anchor.Value2)
                if first.StartsWith("No combinations", StringComparison.OrdinalIgnoreCase) then
                    box first
                else
                    // no spill (older Excel): the block's rows, eight columns ID to Dir; blank rows are ignored
                    norm (ws.Range(anchor, flex.Cells.[flex.Rows.Count, 8]).Value2)

    /// A steel beam sheet the window can read (v0.3.6 or later)
    let isBeamSheet (ws: XlSheet) =
        (tryRange ws "SectionSize").IsSome && (tryRange ws "OAR_Flex_Loads").IsSome

    /// Job details from the sheet header (blank where the sheet has none), for the printed page
    let pageInfo (ws: XlSheet) : PageInfo =
        let safe (f: unit -> string) =
            try
                f ()
            with _ ->
                ""
        // PROJECT and BY sit under JOB No. in the header block (rows +1 and +3)
        let under (rows: int) =
            safe (fun () ->
                match tryRange ws "JobNo" with
                | Some r -> text (norm (ws.Cells.[r.Row + rows, r.Column] :?> XlRange).Value2)
                | None -> "")
        let project = (under 1).Trim()
        { Job = safe (fun () -> (text (value ws "JobNo")).Trim())
          Project = (if project.StartsWith("Project name", StringComparison.OrdinalIgnoreCase) then "" else project)
          By = (under 3).Trim()
          Date =
            safe (fun () ->
                match value ws "CalcDate" with
                | :? float as d when d > 1.0 -> DateTime.FromOADate(d).ToString("dd/MM/yyyy")
                | :? string as t -> t.Trim()
                | _ -> "")
          BeamRef = safe (fun () -> (text (value ws "BeamRef")).Trim())
          Folder = safe (fun () -> (ws.Parent :?> Microsoft.Office.Interop.Excel.Workbook).Path) }

    /// Read the sheet and solve nothing yet: the beam, loads and the list of cases / combinations to review
    let read (ws: XlSheet) : ReviewData =
        let size = value ws "SectionSize"
        let span =
            match tryRange ws "Geom" with
            | Some r -> norm r.Value2
            | None -> value ws "Span"
        if Object.ReferenceEquals(size, missing) || Object.ReferenceEquals(span, missing) then
            failwith "this isn't an OAR steel beam sheet or RFEM member tab, or its layout is too old for View graphics (needs v0.3.6 or later)"
        Functions.reviewData
            (text (value ws "BeamRef"))
            size
            span
            (value ws "E_mod")
            (value ws "IncludeSW")
            (loads ws)
            (combos ws)
            (value ws "PsiL")
            (value ws "PsiS")
            (value ws "ShearDefl")
            (value ws "WindSLSFactor")
            (restraints ws)
            (value ws "Cont_Top")
            (value ws "Cont_Bot")
            (criteria ws)
            (value ws "Grade")
            (kFactors ws)

    // ---------- RFEM member tabs ----------

    /// The OAR.RFEMRESULTS formula of an RFEM member tab (cell W6), "" on other sheets
    let private rfemFormula (ws: XlSheet) =
        match tryRange ws "W6" with
        | None -> ""
        | Some r ->
            let get (prop: string) =
                try
                    // Formula2 (dynamic arrays) is not in the Excel 2013 object model the add-in is built against
                    match r.GetType().InvokeMember(prop, System.Reflection.BindingFlags.GetProperty, null, r, null) with
                    | :? string as f -> f
                    | _ -> ""
                with _ ->
                    ""
            let has (f: string) = f.IndexOf("OAR.RFEMRESULTS(", StringComparison.OrdinalIgnoreCase) >= 0
            match get "Formula2" with
            | f when has f -> f
            | _ ->
                match get "Formula" with
                | f when has f -> f
                | _ -> ""

    /// The arguments of OAR.RFEMRESULTS(...) as written in the formula (top-level commas only)
    let private rfemArgs (formula: string) : string list =
        let key = "OAR.RFEMRESULTS("
        let i = formula.IndexOf(key, StringComparison.OrdinalIgnoreCase)
        if i < 0 then
            []
        else
            let args = ResizeArray<string>()
            let sb = Text.StringBuilder()
            let mutable depth = 0
            let mutable j = i + key.Length
            let mutable fin = false
            while not fin && j < formula.Length do
                let c = formula.[j]
                match c with
                | '(' ->
                    depth <- depth + 1
                    sb.Append c |> ignore
                | ')' when depth = 0 -> fin <- true
                | ')' ->
                    depth <- depth - 1
                    sb.Append c |> ignore
                | ',' when depth = 0 ->
                    args.Add(sb.ToString().Trim())
                    sb.Clear() |> ignore
                | _ -> sb.Append c |> ignore
                j <- j + 1
            args.Add(sb.ToString().Trim())
            List.ofSeq args

    /// One argument evaluated on the sheet, in the shape a worksheet function gets it
    let private evalArg (ws: XlSheet) (a: string) : obj =
        if a = "" then
            missing
        else
            match (try ws.Evaluate(box a) with _ -> null) with
            | :? XlRange as r -> norm r.Value2
            | v -> norm v

    /// An RFEM steel member tab (OAR - RFEM Steel Member Design.xlsx)
    let isRfemSheet (ws: XlSheet) = rfemFormula ws <> ""

    let private cellText (ws: XlSheet) (address: string) =
        try
            (text (norm (ws.Range(address, Type.Missing).Value2))).Trim()
        with _ ->
            ""

    /// Job details from the RFEM tab's header block (JOB No. G1, PROJECT G2, MEMBER G3, BY G4, DATE I1)
    let rfemPageInfo (ws: XlSheet) : PageInfo =
        let project = cellText ws "G2"
        { Job = cellText ws "G1"
          Project = (if project.StartsWith("Project name", StringComparison.OrdinalIgnoreCase) then "" else project)
          By = cellText ws "G4"
          Date =
            (try
                match norm (ws.Range("I1", Type.Missing).Value2) with
                | :? float as d when d > 1.0 -> DateTime.FromOADate(d).ToString("dd/MM/yyyy")
                | v -> (text v).Trim()
             with _ ->
                 "")
          BeamRef = cellText ws "G3"
          Folder = (try (ws.Parent :?> Microsoft.Office.Interop.Excel.Workbook).Path with _ -> "") }

    /// Read an RFEM tab: its OAR.RFEMRESULTS arguments, evaluated, through the same engine run as the tab
    let readRfem (ws: XlSheet) : GraphicsSource =
        let args = rfemArgs (rfemFormula ws) |> List.map (evalArg ws) |> List.toArray
        if args.Length < 13 then
            failwith "this isn't an OAR RFEM steel member tab (OAR.RFEMRESULTS not found in W6)"
        let at i = if i < args.Length then args.[i] else missing
        Functions.rfemGraphics (cellText ws "G3") (at 0) (at 1) (at 2) (at 3) (at 4) (at 5) (at 6) (at 7) (at 8) (at 9)
            (at 10) (at 11) (at 12) (at 13) (evalArg ws "RFEM_Combos")

/// The drawing surface: double-buffered so the hover line doesn't flicker
type private Canvas() as this =
    inherit Control()

    do
        this.SetStyle(
            ControlStyles.AllPaintingInWmPaint
            ||| ControlStyles.UserPaint
            ||| ControlStyles.OptimizedDoubleBuffer
            ||| ControlStyles.ResizeRedraw,
            true
        )

module private Painter =

    let private colour (hex: string) (opacity: float) =
        let c = ColorTranslator.FromHtml hex
        Color.FromArgb(int (255.0 * max 0.0 (min 1.0 opacity)), c)

    let private points (pts: (float * float) list) =
        pts |> List.map (fun (x, y) -> PointF(float32 x, float32 y)) |> List.toArray

    let draw (g: Graphics) (scene: Scene) =
        g.SmoothingMode <- SmoothingMode.AntiAlias
        g.TextRenderingHint <- System.Drawing.Text.TextRenderingHint.ClearTypeGridFit
        for p in scene.Prims do
            match p with
            | PLine(x1, y1, x2, y2, c, w, dashed) ->
                use pen = new Pen(colour c 1.0, float32 w)
                if dashed then pen.DashStyle <- DashStyle.Dash
                g.DrawLine(pen, float32 x1, float32 y1, float32 x2, float32 y2)
            | PPolygon(pts, fill, opacity, stroke, w) ->
                let arr = points pts
                if arr.Length >= 3 then
                    use brush = new SolidBrush(colour fill opacity)
                    g.FillPolygon(brush, arr)
                    if stroke <> "" then
                        use pen = new Pen(colour stroke 1.0, float32 w)
                        g.DrawPolygon(pen, arr)
            | PPolyline(pts, c, w) ->
                let arr = points pts
                if arr.Length >= 2 then
                    use pen = new Pen(colour c 1.0, float32 w)
                    pen.LineJoin <- LineJoin.Round
                    g.DrawLines(pen, arr)
            | PText(x, y, t, c, size, align, bold) ->
                let style = if bold then FontStyle.Bold else FontStyle.Regular
                use font = new Font("Segoe UI", float32 (size * 96.0 / 72.0), style, GraphicsUnit.Pixel)
                use brush = new SolidBrush(colour c 1.0)
                use fmt = new StringFormat(StringFormat.GenericTypographic)
                fmt.Alignment <-
                    (match align with
                     | Align.Left -> StringAlignment.Near
                     | Align.Centre -> StringAlignment.Center
                     | Align.Right -> StringAlignment.Far)
                fmt.LineAlignment <- StringAlignment.Center
                fmt.FormatFlags <- fmt.FormatFlags ||| StringFormatFlags.NoWrap ||| StringFormatFlags.NoClip
                g.DrawString(t, font, brush, PointF(float32 x, float32 y), fmt)

/// Printing the picture (to a printer, or straight to a PDF file through Windows' PDF printer)
module private Printer =

    let pdfPrinter = "Microsoft Print to PDF"

    let hasPdfPrinter () =
        try
            [ for p in Printing.PrinterSettings.InstalledPrinters -> string p ] |> List.exists (fun p -> p = pdfPrinter)
        with _ ->
            false

    /// A4 landscape or portrait, 12 mm margins, on whichever printer the document is set to
    let setPage (portrait: bool) (doc: Printing.PrintDocument) =
        let a4 =
            [ for o in doc.PrinterSettings.PaperSizes -> box o ]
            |> List.tryPick (fun o ->
                match o with
                | :? Printing.PaperSize as sz when sz.Kind = Printing.PaperKind.A4 -> Some sz
                | _ -> None)
        match a4 with
        | Some sz -> doc.DefaultPageSettings.PaperSize <- sz
        | None -> ()
        doc.DefaultPageSettings.Landscape <- not portrait
        doc.DefaultPageSettings.Margins <- Printing.Margins(47, 47, 47, 47)

    /// One page: job header, the picture scaled to the page width, footer.
    /// `makeScene width height` builds the picture for a drawing area of that shape.
    let page (info: PageInfo) (makeScene: float -> float -> Scene) (e: Printing.PrintPageEventArgs) =
        let g = e.Graphics
        let m = e.MarginBounds
        let left, top, width, height = float32 m.Left, float32 m.Top, float32 m.Width, float32 m.Height
        use bold = new Font("Segoe UI", 10.0f, FontStyle.Bold)
        use small = new Font("Segoe UI", 8.0f)
        use dark = new SolidBrush(Color.FromArgb(34, 34, 34))
        use grey = new SolidBrush(Color.FromArgb(110, 110, 110))
        use rule = new Pen(Color.FromArgb(70, 90, 82), 1.5f)
        use far = new StringFormat(Alignment = StringAlignment.Far)
        // header: firm and job on the left, date and initials on the right (units are 1/100 inch)
        g.DrawString("OAR Consulting Engineers Pty Ltd", bold, dark, left, top)
        let job =
            [ (if info.Job = "" then "" else "Job " + info.Job); info.Project; info.BeamRef ]
            |> List.filter (fun t -> t <> "")
        g.DrawString(String.Join("   ·   ", job), small, grey, left, top + 18.0f)
        let right = RectangleF(left, top, width, 34.0f)
        g.DrawString("Loads and analysis", bold, dark, right, far)
        let stamp = [ info.Date; (if info.By = "" then "" else "By " + info.By) ] |> List.filter (fun t -> t <> "")
        g.DrawString(String.Join("   ·   ", stamp), small, grey, RectangleF(left, top + 18.0f, width, 16.0f), far)
        g.DrawLine(rule, left, top + 38.0f, left + width, top + 38.0f)
        // footer
        let version = Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3)
        g.DrawString(sprintf "OAR Steel %s  ·  same engine and inputs as the calculation sheet" version, small, grey, left, top + height - 12.0f)
        g.DrawString(DateTime.Now.ToString("dd/MM/yyyy HH:mm"), small, grey, RectangleF(left, top + height - 12.0f, width, 14.0f), far)
        // the picture: drawn at about screen size for the page width (so the text prints the same size on a
        // landscape or a portrait page), scaled to the space between header and footer
        let areaTop, areaHeight = top + 44.0f, height - 44.0f - 18.0f
        let logicalWidth = float width * 0.97
        let k = float width / logicalWidth
        let scene = makeScene logicalWidth (float areaHeight / k)
        let state = g.Save()
        g.TranslateTransform(left, areaTop)
        g.ScaleTransform(float32 k, float32 k)
        Painter.draw g scene
        g.Restore state
        e.HasMorePages <- false

    let document (title: string) (info: PageInfo) (makeScene: float -> float -> Scene) =
        let doc = new Printing.PrintDocument()
        doc.DocumentName <- title
        doc.PrintController <- new Printing.StandardPrintController()
        doc.PrintPage.Add(fun e -> page info makeScene e)
        doc

/// View graphics > Place on sheet: the picture showing in the window, put on the sheet below the print area
/// (its own page) and added to the print area, so it prints with the calcs. The case and the ticked parts are
/// kept with the picture, which is redrawn from the sheet at every print / PDF and OAR > Tidy for print, so
/// what prints is always current. Delete the picture to drop it.
module private SheetPicture =

    type XlSheet = Microsoft.Office.Interop.Excel.Worksheet
    type XlRange = Microsoft.Office.Interop.Excel.Range

    let private shapeName = "OAR_Graphics"
    let private anchorName = "OAR_GraphicsTop"
    let private tag = "OAR graphics"
    /// logical width the picture is drawn at (the window's units), and the pixels per unit of the image
    let private drawWidth, pixelsPer = 1000.0, 2.4

    /// The sheet's graphics source (beam sheet or RFEM tab), as the window reads it
    let source (ws: XlSheet) : GraphicsSource =
        if SheetInputs.isRfemSheet ws then SheetInputs.readRfem ws else Graphics.ofBeam (SheetInputs.read ws)

    let private encode (id: string) (v: ReviewView) =
        let b x = if x then "1" else "0"
        String.Join("|", [ tag; id; b v.Loads + b v.Reactions + b v.Shear + b v.Moment + b v.Deflection + b v.Restraints + b v.Limit + b v.Capacity ])

    let private decode (s: string) : (string * ReviewView) option =
        match (if isNull s then "" else s).Split('|') with
        | [| t; id; f |] when t = tag && f.Length = 8 ->
            let at i = f.[i] = '1'
            Some(id,
                 { Loads = at 0; Reactions = at 1; Shear = at 2; Moment = at 3; Deflection = at 4; Restraints = at 5; Limit = at 6; Capacity = at 7 })
        | _ -> None

    let private find (ws: XlSheet) : Microsoft.Office.Interop.Excel.Shape option =
        [ for o in (ws.Shapes :> Collections.IEnumerable) -> o :?> Microsoft.Office.Interop.Excel.Shape ]
        |> List.tryFind (fun sh -> sh.Name = shapeName)

    let private colName (n: int) =
        let rec go n acc = if n <= 0 then acc else go ((n - 1) / 26) (string (char (int 'A' + (n - 1) % 26)) + acc)
        go n ""

    let private anchorRow (ws: XlSheet) =
        try
            Some((ws.Names.Item(box anchorName, Type.Missing, Type.Missing)).RefersToRange.Row)
        with _ ->
            None

    let private printArea (ws: XlSheet) : XlRange option =
        try
            match ws.PageSetup.PrintArea with
            | a when not (String.IsNullOrWhiteSpace a) -> Some(ws.Range(a, Type.Missing))
            | _ -> None
        with _ ->
            None

    /// The picture as a PNG file (temporary)
    let private render (scene: Scene) =
        let w, h = scene.Width, scene.Height
        use bmp = new Bitmap(int (w * pixelsPer), int (h * pixelsPer))
        bmp.SetResolution(float32 (96.0 * pixelsPer), float32 (96.0 * pixelsPer))
        do
            use g = Graphics.FromImage bmp
            g.Clear Color.White
            g.ScaleTransform(float32 pixelsPer, float32 pixelsPer)
            Painter.draw g scene
        let path = IO.Path.Combine(IO.Path.GetTempPath(), "OAR_Graphics_" + Guid.NewGuid().ToString("N") + ".png")
        bmp.Save(path, Imaging.ImageFormat.Png)
        path

    /// Put (or replace) the picture of one case on the sheet. Returns what was done, for the status bar.
    let place (ws: XlSheet) (src: GraphicsSource) (item: ReviewItem) (v: ReviewView) =
        let case = src.Solve item
        let scene = case.Draw v drawWidth (drawWidth * 0.72)
        let file = render scene
        try
            let old = find ws
            let pa = printArea ws
            // first time: two rows below the print area (or the used range); after that the same place
            let top =
                match anchorRow ws with
                | Some r -> r
                | None ->
                    match pa with
                    | Some r -> r.Row + r.Rows.Count + 1
                    | None -> ws.UsedRange.Row + ws.UsedRange.Rows.Count + 1
            old |> Option.iter (fun sh -> sh.Delete())
            let firstCol, lastCol =
                match pa with
                | Some r when r.Columns.Count >= 3 -> r.Column, r.Column + r.Columns.Count - 1
                | _ -> 1, 11
            // the picture spans the columns inside the print area's outer ones (B:J on the OAR sheets)
            let band = ws.Range(ws.Cells.Item(top + 1, firstCol + 1), ws.Cells.Item(top + 1, lastCol - 1))
            let width = Convert.ToDouble band.Width
            let height = width * scene.Height / scene.Width
            let shp =
                ws.Shapes.AddPicture(file, Microsoft.Office.Core.MsoTriState.msoFalse, Microsoft.Office.Core.MsoTriState.msoTrue,
                                     float32 (Convert.ToDouble band.Left), float32 (Convert.ToDouble band.Top), float32 width, float32 height)
            shp.Name <- shapeName
            shp.AlternativeText <- encode item.Id v
            shp.Placement <- Microsoft.Office.Interop.Excel.XlPlacement.xlMove
            let caption = ws.Cells.Item(top, firstCol + 1) :?> XlRange
            let text = sprintf "View graphics  ·  %s  ·  redrawn %s (at each print, PDF and Tidy for print)" item.Id (DateTime.Now.ToString("dd MMM yyyy HH:mm"))
            caption.Value2 <- box text
            caption.Font.Italic <- box true
            caption.Font.Size <- box 8.0
            caption.Font.Color <- box (ColorTranslator.ToOle(Color.FromArgb(119, 119, 119)))
            if (anchorRow ws).IsNone then
                ws.Names.Add(anchorName, box (sprintf "='%s'!$A$%d" (ws.Name.Replace("'", "''")) top)) |> ignore
                // its own page
                try
                    (ws.Rows.Item(top, Type.Missing) :?> XlRange).PageBreak <- int Microsoft.Office.Interop.Excel.XlPageBreak.xlPageBreakManual
                with _ ->
                    ()
            // print area down to the bottom of the picture
            let bottom = shp.BottomRightCell.Row
            let paTop, paBottom =
                match pa with
                | Some r -> r.Row, r.Row + r.Rows.Count - 1
                | None -> 1, bottom
            if bottom > paBottom then
                ws.PageSetup.PrintArea <- sprintf "$%s$%d:$%s$%d" (colName firstCol) paTop (colName lastCol) bottom
            sprintf "View graphics: %s placed on the sheet from row %d (prints on its own page)" item.Id top
        finally
            try
                IO.File.Delete file
            with _ ->
                ()

    /// Redraw the sheet's picture, if it has one, from the sheet as it is now. Returns true if it did.
    let refresh (ws: XlSheet) =
        match find ws with
        | None -> false
        | Some sh ->
            match decode sh.AlternativeText with
            | None -> false
            | Some(id, v) ->
                let src = source ws
                let item =
                    match src.Items |> List.tryFind (fun i -> i.Id = id) with
                    | Some i -> Some i
                    | None -> src.Items |> List.tryHead
                match item with
                | Some i ->
                    place ws src i v |> ignore
                    true
                | None -> false

type private ReviewForm(load: unit -> GraphicsSource, pageInfo: unit -> PageInfo, placeOnSheet: GraphicsSource -> ReviewItem -> ReviewView -> string) as this =
    inherit Form()
    let tree =
        new TreeView(Dock = DockStyle.Left, Width = 215, HideSelection = false, ShowLines = false, ShowRootLines = false,
                     ShowPlusMinus = false, FullRowSelect = true, ShowNodeToolTips = true, BorderStyle = BorderStyle.None)
    let top = new FlowLayoutPanel(Dock = DockStyle.Top, Height = 36, WrapContents = false, Padding = Padding(10, 7, 8, 0))
    let check (text: string) = new CheckBox(Text = text, Checked = true, AutoSize = true, Margin = Padding(0, 3, 16, 0))
    let cbLoads = check "Loads"
    let cbReactions = check "Reactions"
    let cbShear = check "Shear"
    let cbMoment = check "Moment"
    let cbDeflection = check "Deflection"
    let cbRestraints = check "Restraints"
    let cbLimit = check "Deflection limit"
    let cbCapacity = check "Moment capacity"
    let refresh = new Button(Text = "Refresh from sheet", AutoSize = true, Margin = Padding(12, 0, 0, 0))
    let savePdf = new Button(Text = "Save PDF", AutoSize = true, Margin = Padding(6, 0, 0, 0))
    let print = new Button(Text = "Print…", AutoSize = true, Margin = Padding(6, 0, 0, 0))
    let toSheet = new Button(Text = "Place on sheet", AutoSize = true, Margin = Padding(6, 0, 0, 0))
    let cbPortrait = new CheckBox(Text = "Portrait", Checked = false, AutoSize = true, Margin = Padding(10, 3, 0, 0))
    let status =
        new Label(Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Padding = Padding(10, 0, 0, 0),
                  BackColor = Color.FromArgb(244, 244, 244))
    let canvas = new Canvas(Dock = DockStyle.Fill, BackColor = Color.White)
    let hint = "Move the mouse along the beam for the values at a point.  Pick a case or combination on the left."

    let mutable data: GraphicsSource option = None
    let mutable solution: GraphicsCase option = None
    let mutable scene: Scene option = None
    let mutable problem = ""
    let mutable hover = nan

    let scale () =
        use g = canvas.CreateGraphics()
        float g.DpiX / 96.0

    let view () : ReviewView =
        { Loads = cbLoads.Checked
          Reactions = cbReactions.Checked
          Shear = cbShear.Checked
          Moment = cbMoment.Checked
          Deflection = cbDeflection.Checked
          Restraints = cbRestraints.Checked
          Limit = cbLimit.Checked
          Capacity = cbCapacity.Checked }

    /// Rebuild the picture for the current case, tick boxes and window size
    let redraw () =
        scene <- None
        match solution with
        | Some sol ->
            try
                let s = scale ()
                scene <- Some(sol.Draw (view ()) (float canvas.ClientSize.Width / s) (float canvas.ClientSize.Height / s))
                problem <- ""
            with e ->
                problem <- e.Message
        | _ -> ()
        canvas.Invalidate()

    let select (item: ReviewItem) =
        solution <- None
        match data with
        | Some d ->
            try
                solution <- Some(d.Solve item)
                problem <- ""
            with e ->
                problem <- item.Id + ": " + e.Message
        | None -> ()
        hover <- nan
        status.Text <- hint
        redraw ()

    /// Print what is showing (the selected case and the ticked parts) on one A4 page, landscape or portrait:
    /// to a PDF file when `toPdf`, otherwise through the print dialog
    let output (toPdf: bool) =
        match solution with
        | Some sol ->
            try
                let info = pageInfo ()
                let v = view ()
                let title = sprintf "%s %s - loads and analysis" (if info.BeamRef = "" then "Beam" else info.BeamRef) sol.Item.Id
                use doc = Printer.document title info (fun w h -> sol.Draw v w h)
                if toPdf && Printer.hasPdfPrinter () then
                    let clean = String(title |> Seq.map (fun c -> if Array.contains c (IO.Path.GetInvalidFileNameChars()) then '-' else c) |> Seq.toArray)
                    use dialog = new SaveFileDialog(Title = "Save loads and analysis as PDF", Filter = "PDF (*.pdf)|*.pdf", FileName = clean + ".pdf", OverwritePrompt = true)
                    if info.Folder <> "" && IO.Directory.Exists info.Folder then dialog.InitialDirectory <- info.Folder
                    if dialog.ShowDialog(this) = DialogResult.OK then
                        doc.PrinterSettings.PrinterName <- Printer.pdfPrinter
                        doc.PrinterSettings.PrintToFile <- true
                        doc.PrinterSettings.PrintFileName <- dialog.FileName
                        Printer.setPage cbPortrait.Checked doc
                        doc.Print()
                        status.Text <- "Saved " + dialog.FileName
                        try
                            Diagnostics.Process.Start(dialog.FileName) |> ignore
                        with _ ->
                            ()
                else
                    if toPdf then
                        MessageBox.Show(this, "The 'Microsoft Print to PDF' printer isn't installed on this computer, so pick a printer (or another PDF printer) instead.", "OAR Steel – Graphics") |> ignore
                    use dialog = new PrintDialog(Document = doc, UseEXDialog = true, AllowSomePages = false)
                    Printer.setPage cbPortrait.Checked doc
                    if dialog.ShowDialog(this) = DialogResult.OK then
                        Printer.setPage cbPortrait.Checked doc
                        doc.Print()
                        status.Text <- "Sent to " + doc.PrinterSettings.PrinterName
            with e ->
                MessageBox.Show(this, "Couldn't print: " + e.Message, "OAR Steel – Graphics", MessageBoxButtons.OK, MessageBoxIcon.Warning) |> ignore
        | _ -> ()

    /// Read the sheet again and fill the list, keeping the selected case if it is still there
    let reload () =
        let keep =
            match solution with
            | Some s -> s.Item.Id
            | None -> ""
        try
            let d = load ()
            data <- Some d
            problem <- ""
            this.Text <- "OAR Steel – Graphics – " + d.Title
            tree.BeginUpdate()
            tree.Nodes.Clear()
            let mutable first: TreeNode = null
            let mutable kept: TreeNode = null
            // an RFEM tab has no applied loads, reactions or deflection limits
            for cb in [ cbLoads; cbReactions; cbLimit ] do
                cb.Visible <- d.HasLoads
            for g in d.Groups do
                let items = d.Items |> List.filter (fun i -> i.Group = g)
                if not items.IsEmpty then
                    let parent = tree.Nodes.Add g
                    parent.ForeColor <- Color.FromArgb(110, 110, 110)
                    for i in items do
                        let node = parent.Nodes.Add i.Id
                        node.Tag <- box i
                        node.ToolTipText <- i.Description
                        if isNull first then first <- node
                        if i.Id = keep then kept <- node
            tree.ExpandAll()
            tree.EndUpdate()
            let pick = if isNull kept then first else kept
            if isNull pick then
                solution <- None
                problem <- "There are no loads or combinations on this sheet to review."
                redraw ()
            else
                // selecting the node runs `select` through AfterSelect
                tree.SelectedNode <- null
                tree.SelectedNode <- pick
        with e ->
            data <- None
            solution <- None
            tree.Nodes.Clear()
            problem <- e.Message
            redraw ()

    do
        this.Text <- "OAR Steel – Graphics"
        this.Font <- new Font("Segoe UI", 9.0f)
        this.ClientSize <- Size(1220, 860)
        this.MinimumSize <- Size(820, 560)
        this.StartPosition <- FormStartPosition.CenterScreen
        this.ShowIcon <- false
        this.BackColor <- Color.White
        status.Text <- hint
        top.Controls.AddRange([| cbLoads :> Control; cbReactions :> Control; cbShear :> Control; cbMoment :> Control
                                 cbDeflection :> Control; cbLimit :> Control; cbCapacity :> Control; cbRestraints :> Control; refresh :> Control; savePdf :> Control
                                 print :> Control; cbPortrait :> Control; toSheet :> Control |])
        this.Controls.Add canvas
        this.Controls.Add top
        this.Controls.Add status
        this.Controls.Add tree
        // the fill control has to be in front of the docked ones to get the space that is left
        canvas.BringToFront()

        tree.AfterSelect.Add(fun e ->
            match (if isNull e.Node then null else e.Node.Tag) with
            | :? ReviewItem as item -> select item
            | _ -> ())
        for cb in [ cbLoads; cbReactions; cbShear; cbMoment; cbDeflection; cbRestraints; cbLimit; cbCapacity ] do
            cb.CheckedChanged.Add(fun _ -> redraw ())
        refresh.Click.Add(fun _ -> reload ())
        savePdf.Click.Add(fun _ -> output true)
        toSheet.Click.Add(fun _ ->
            match data, solution with
            | Some d, Some sol ->
                try
                    status.Text <- placeOnSheet d sol.Item (view ())
                with e ->
                    MessageBox.Show(this, "Couldn't place the picture on the sheet: " + e.Message + "

(A protected sheet has to be unprotected first.)",
                                    "OAR Steel – Graphics", MessageBoxButtons.OK, MessageBoxIcon.Warning) |> ignore
            | _ -> ())
        print.Click.Add(fun _ -> output false)
        canvas.Resize.Add(fun _ -> redraw ())
        canvas.MouseLeave.Add(fun _ ->
            hover <- nan
            status.Text <- hint
            canvas.Invalidate())
        canvas.MouseMove.Add(fun e ->
            match scene, solution with
            | Some sc, Some sol ->
                let x = float e.X / scale ()
                if x >= sc.X0 && x <= sc.X1 then
                    hover <- x
                    status.Text <- sol.Readout (sc.Length * (x - sc.X0) / (sc.X1 - sc.X0))
                else
                    hover <- nan
                    status.Text <- hint
                canvas.Invalidate()
            | _ -> ())
        canvas.Paint.Add(fun e ->
            let g = e.Graphics
            g.Clear Color.White
            let s = float32 (float g.DpiX / 96.0)
            g.ScaleTransform(s, s)
            match scene with
            | Some sc ->
                Painter.draw g sc
                if not (Double.IsNaN hover) then
                    use pen = new Pen(Color.FromArgb(150, 90, 90, 90), 1.0f)
                    g.DrawLine(pen, float32 hover, 46.0f, float32 hover, float32 sc.Height - 4.0f)
            | None -> ()
            if problem <> "" then
                use font = new Font("Segoe UI", 10.0f)
                use brush = new SolidBrush(Color.FromArgb(192, 57, 43))
                let area = RectangleF(20.0f, 60.0f, float32 canvas.ClientSize.Width / s - 40.0f, 200.0f)
                g.DrawString("Can't draw this: " + problem, font, brush, area))
        this.Shown.Add(fun _ -> reload ())

    /// Read the sheet again and redraw (keeps the selected case and the tick boxes)
    member _.Reload() = reload ()

module ReviewWindow =

    let mutable private current: ReviewForm option = None
    let mutable private sheet: Microsoft.Office.Interop.Excel.Worksheet = null
    let mutable private pending = false

    let private openForm () =
        match current with
        | Some f when not f.IsDisposed -> Some f
        | _ -> None

    /// Queue one refresh for when Excel is idle (after it has recalculated); several requests in a row
    /// give one refresh, and the window never takes the focus away from the sheet.
    let private queueReload () =
        if (openForm ()).IsSome && not pending then
            pending <- true
            try
                ExcelAsyncUtil.QueueAsMacro(
                    ExcelAction(fun () ->
                        pending <- false
                        match openForm () with
                        | Some f -> f.Reload()
                        | None -> ())
                )
            with _ ->
                pending <- false

    /// Called by the add-in after any cell is edited: an open window re-reads its sheet and redraws
    let sheetChanged () = queueReload ()

    /// Called by the add-in when another sheet (or workbook) is brought forward: an open window switches
    /// to that tab if it is a steel beam sheet, and otherwise keeps showing the beam it had
    /// Redraw the View graphics pictures placed on a workbook's sheets (before a print or PDF, and on Tidy for
    /// print), so they show the sheets as they are now. Returns how many were redrawn.
    let refreshPictures (sheets: Microsoft.Office.Interop.Excel.Worksheet list) =
        sheets |> List.sumBy (fun ws -> try (if SheetPicture.refresh ws then 1 else 0) with _ -> 0)

    /// An RFEM steel member tab (OAR.RFEMRESULTS in W6)
    let isRfemSheet (ws: Microsoft.Office.Interop.Excel.Worksheet) = SheetInputs.isRfemSheet ws

    let sheetActivated (sh: obj) =
        match sh with
        | :? Microsoft.Office.Interop.Excel.Worksheet as ws when (openForm ()).IsSome && (SheetInputs.isBeamSheet ws || SheetInputs.isRfemSheet ws) ->
            sheet <- ws
            queueReload ()
        | _ -> ()

    /// Open (or replace) the review window for a sheet. The window stays open beside Excel, follows edits
    /// to the workbook (sheetChanged) and the beam tab in front (sheetActivated).
    let show (excelHwnd: int) (ws: Microsoft.Office.Interop.Excel.Worksheet) =
        match openForm () with
        | Some f -> f.Close()
        | None -> ()
        sheet <- ws
        // the sheet in front decides each time (the window follows the tab brought forward)
        let load () =
            if SheetInputs.isRfemSheet sheet then SheetInputs.readRfem sheet
            else Graphics.ofBeam (SheetInputs.read sheet)
        let info () =
            if SheetInputs.isRfemSheet sheet then SheetInputs.rfemPageInfo sheet else SheetInputs.pageInfo sheet
        let form = new ReviewForm(load, info, (fun src item v -> SheetPicture.place sheet src item v))
        current <- Some form
        let owner =
            { new IWin32Window with
                member _.Handle = IntPtr excelHwnd }
        form.Show owner
