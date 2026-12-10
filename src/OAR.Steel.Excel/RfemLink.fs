/// OAR > Import from RFEM: reads the active RFEM 6 model through the RFEM WebService (Dlubal's own C# client,
/// Dlubal.RFEMWebServiceLibrary) and writes the "RFEM Data" sheet that the RFEM steel member tabs read.
/// All the sorting (stations, member-set chaining, reversed members, ULS / SLS) is in OAR.Steel.Core.RfemImport.
namespace OAR.Steel.Excel

open System
open System.ServiceModel
open ExcelDna.Integration
open Microsoft.Office.Interop.Excel
open OAR.Steel

type private RfemModel = Dlubal.WS.Rfem6.Model.RfemModelClient
type private RfemApp = Dlubal.WS.Rfem6.Application.RfemApplicationClient
type private ObjTypes = Dlubal.WS.Rfem6.Model.object_types
type private CaseTypes = Dlubal.WS.Rfem6.Model.case_object_types
type private Axes = Dlubal.WS.Rfem6.Model.axes_type

module RfemLink =

    /// RFEM WebService application address (RFEM > Options > Program Options > Web Services)
    let mutable address = "http://localhost:8081"

    let dataSheetName = "RFEM Data"

    let private binding () =
        let b = BasicHttpBinding()
        b.SendTimeout <- TimeSpan.FromMinutes 10.0
        b.ReceiveTimeout <- TimeSpan.FromMinutes 10.0
        b.OpenTimeout <- TimeSpan.FromSeconds 20.0
        b.MaxReceivedMessageSize <- int64 Int32.MaxValue
        b.MaxBufferSize <- Int32.MaxValue
        b.ReaderQuotas <- Xml.XmlDictionaryReaderQuotas.Max
        // localhost: never send it to a corporate proxy
        b.UseDefaultWebProxy <- false
        b

    /// RFEM keeps its window locked ("Application is locked by connection of an external application")
    /// while a client's HTTP connection to its WebService is open. .NET keeps an idle connection in its
    /// pool for 100 s after the last call, so for RFEM's address it is cut to 1 s: the lock clears as soon
    /// as the import is done.
    let private shortIdle (url: string) =
        try
            Net.ServicePointManager.FindServicePoint(Uri url).MaxIdleTime <- 1000
        with _ ->
            ()

    let private close (c: ICommunicationObject) =
        try
            if c.State = CommunicationState.Faulted then c.Abort() else c.Close()
        with _ ->
            c.Abort()

    let private optLoc (specified: bool) (v: float) = if specified then Some v else None

    /// Read the active model and sort it into design units. progress: short text for the status bar.
    let read (progress: string -> unit) : RfemImportResult =
        let log = ResizeArray<string>()
        shortIdle address
        let app = new RfemApp(binding (), EndpointAddress(address))
        let modelUrl =
            try
                app.get_active_model ()
            with e ->
                close app
                failwithf "could not reach RFEM at %s – is RFEM 6 open, with its WebService server running (Options > Program Options > Web Services)? (%s)" address e.Message
        // the active model's name: get_model_list gives every open model, so find the one whose address
        // (get_model i) is the active model's (it used to list them all)
        let modelName =
            let same (a: string) (b: string) =
                let n (u: string) = (if isNull u then "" else u).Trim().TrimEnd('/').ToLowerInvariant()
                n a = n b
            try
                match app.get_model_list () with
                | null
                | [||] -> modelUrl
                | [| only |] -> only
                | names ->
                    names
                    |> Array.indexed
                    |> Array.tryFind (fun (i, _) ->
                        try
                            same (app.get_model i) modelUrl
                        with _ ->
                            false)
                    |> Option.map snd
                    |> Option.defaultValue modelUrl
            with _ ->
                modelUrl
        close app
        shortIdle modelUrl
        let model = new RfemModel(binding (), EndpointAddress(modelUrl))
        try
            let numbers t =
                try
                    model.get_all_object_numbers (t, 0) |> Option.ofObj |> Option.defaultValue [||] |> List.ofArray
                with _ ->
                    []

            // ---- members and member sets ----
            progress "reading members"
            let members =
                [ for no in numbers ObjTypes.E_OBJECT_TYPE_MEMBER do
                      let m = model.get_member no
                      let ns, ne =
                          if m.node_start > 0 && m.node_end > 0 then Some m.node_start, Some m.node_end
                          elif m.line > 0 then
                              try
                                  match model.get_line(m.line).definition_nodes with
                                  | null -> None, None
                                  | d when d.Length >= 2 -> Some d.[0], Some d.[d.Length - 1]
                                  | _ -> None, None
                              with _ ->
                                  None, None
                          else None, None
                      yield
                          { RfemModelMember.No = no
                            NodeStart = ns
                            NodeEnd = ne
                            Length = if m.length > 0.0 then Some m.length else None } ]
            let sets =
                [ for no in numbers ObjTypes.E_OBJECT_TYPE_MEMBER_SET do
                      let s = model.get_member_set no
                      yield
                          { RfemModelSet.No = no
                            Name = (if isNull s.name then "" else s.name)
                            Members = (s.members |> Option.ofObj |> Option.defaultValue [||] |> List.ofArray)
                            Continuous = (s.set_type = Dlubal.WS.Rfem6.Model.member_set_set_type.SET_TYPE_CONTINUOUS) } ]
            let lengths = members |> List.choose (fun m -> m.Length |> Option.map (fun l -> m.No, l)) |> Map.ofList
            let units0 = RfemImport.units members sets log

            // ---- combinations and design situations ----
            progress "reading combinations"
            let ds =
                [ for no in numbers ObjTypes.E_OBJECT_TYPE_DESIGN_SITUATION do
                      let d = model.get_design_situation no
                      yield no, ((if isNull d.name then "" else d.name), (if isNull d.design_situation_type then "" else d.design_situation_type)) ]
                |> Map.ofList
            let combos =
                [ for no in numbers ObjTypes.E_OBJECT_TYPE_LOAD_COMBINATION do
                      let c = model.get_load_combination no
                      let dsNo = if c.design_situationSpecified && c.design_situation > 0 then Some c.design_situation else None
                      let dsName, dsType = dsNo |> Option.bind ds.TryFind |> Option.defaultValue ("", "")
                      let name = if isNull c.name then "" else c.name
                      let cls =
                          match RfemImport.classify dsName dsType with
                          | "?" -> RfemImport.classify name ""
                          | k -> k
                      yield { No = no; Name = name; DesignSituation = dsNo; DsName = dsName; DsType = dsType; Class = cls } ]
            let unknown = combos |> List.filter (fun c -> c.Class = "?") |> List.map (fun c -> sprintf "CO%d" c.No)
            if not unknown.IsEmpty then
                log.Add(sprintf "not classified ULS / SLS (no design situation): %s" (String.Join(", ", unknown)))

            // ---- results ----
            let memberNos = members |> List.map (fun m -> m.No)
            let perMember (f: Dlubal.WS.Rfem6.Model.object_location[] -> 'R[]) =
                [ for m in memberNos do
                      let loc = Dlubal.WS.Rfem6.Model.object_location(``type`` = ObjTypes.E_OBJECT_TYPE_MEMBER, no = m, parent_no = 0)
                      match (try f [| loc |] with _ -> null) with
                      | null -> ()
                      | rows -> yield! rows ]
            let toForce (r: Dlubal.WS.Rfem6.Model.members_internal_forces_row) =
                let v = r.row
                { RfemRawForce.MemberNo = v.member_no
                  Location = optLoc v.locationSpecified v.location
                  Description = (if isNull r.description then "" else r.description)
                  Label = (if isNull v.internal_force_label then "" else v.internal_force_label)
                  Specification = (if isNull v.specification then "" else v.specification)
                  N = v.internal_force_n
                  Vy = v.internal_force_vy
                  Vz = v.internal_force_vz
                  Mt = v.internal_force_mt
                  My = v.internal_force_my
                  Mz = v.internal_force_mz }
            let toDefl (r: Dlubal.WS.Rfem6.Model.members_local_deformations_row) =
                let v = r.row
                { RfemRawDeflection.MemberNo = v.member_no
                  Location = optLoc v.locationSpecified v.location
                  Description = (if isNull r.description then "" else r.description)
                  Label = (if isNull v.deformation_label then "" else v.deformation_label)
                  Uy = v.displacement_y
                  Uz = v.displacement_z }
            let specs = Collections.Generic.Dictionary<int, string>()
            let forces = ResizeArray<_>()
            let defls = ResizeArray<_>()
            let mutable missing = Map.empty<int, int list>
            for c in combos do
                let solved =
                    try
                        model.has_results (CaseTypes.E_OBJECT_TYPE_LOAD_COMBINATION, c.No)
                    with _ ->
                        true
                if not solved then
                    log.Add(sprintf "CO%d has no results (not calculated)" c.No)
                elif c.Class <> "?" then
                    progress (sprintf "reading CO%d" c.No)
                    let raw =
                        let all =
                            try
                                model.get_results_for_members_internal_forces (CaseTypes.E_OBJECT_TYPE_LOAD_COMBINATION, c.No, null, Axes.MEMBER_AXES)
                            with _ ->
                                null
                        let rows = (if isNull all then [] else all |> Array.map toForce |> List.ofArray)
                        if (RfemImport.stations rows).Count >= max 1 (memberNos.Length / 2) then rows
                        else
                            perMember (fun loc -> model.get_results_for_members_internal_forces (CaseTypes.E_OBJECT_TYPE_LOAD_COMBINATION, c.No, loc, Axes.MEMBER_AXES))
                            |> List.map toForce
                    for r in raw do
                        if r.Specification <> "" && not (specs.ContainsKey r.MemberNo) then specs.[r.MemberNo] <- r.Specification
                    let sts = RfemImport.stations raw
                    for m in memberNos do
                        if not (sts.ContainsKey m) then
                            missing <- missing |> Map.add m (c.No :: (defaultArg (missing.TryFind m) []))
                    for u in units0 do
                        for (x, n, vy, vz, mt, my, mz) in RfemImport.stitch u.Ordered sts lengths do
                            forces.Add((u.Id, sprintf "CO%d" c.No, c.Class, x, n, vy, vz, mt, my, mz))
                    if c.Class = "SLS" then
                        let draw =
                            let all =
                                try
                                    model.get_results_for_members_local_deformations (CaseTypes.E_OBJECT_TYPE_LOAD_COMBINATION, c.No, null, Axes.MEMBER_AXES)
                                with _ ->
                                    null
                            let rows = (if isNull all then [] else all |> Array.map toDefl |> List.ofArray)
                            if (RfemImport.deflectionStations rows).Count >= max 1 (memberNos.Length / 2) then rows
                            else
                                perMember (fun loc -> model.get_results_for_members_local_deformations (CaseTypes.E_OBJECT_TYPE_LOAD_COMBINATION, c.No, loc, Axes.MEMBER_AXES))
                                |> List.map toDefl
                        let dst = RfemImport.deflectionStations draw
                        for u in units0 do
                            for (x, uz, uy) in RfemImport.stitchDeflections u.Ordered dst lengths do
                                defls.Add((u.Id, sprintf "CO%d" c.No, x, uz, uy))
            for KeyValue(m, cos) in missing do
                log.Add(sprintf "member %d: no results in %s (rigid / result member, or not calculated?)" m (String.Join(", ", cos |> List.rev |> List.map (sprintf "CO%d"))))
            let specMap = specs |> Seq.map (fun kv -> kv.Key, kv.Value) |> Map.ofSeq
            let units = units0 |> List.map (fun u -> RfemImport.describe u specMap lengths log)
            { Model = modelName
              Units = units
              Combos = combos
              Forces = List.ofSeq forces
              Deflections = List.ofSeq defls
              Log = List.ofSeq log }
        finally
            close model

    // ---------- writing the RFEM Data sheet ----------

    let private toArray (header: string list) (rows: obj list list) : obj[,] =
        let cols = header.Length
        let a = Array2D.create (rows.Length + 1) cols (box "")
        header |> List.iteri (fun j h -> a.[0, j] <- box h)
        rows |> List.iteri (fun i r -> r |> List.iteri (fun j v -> if j < cols then a.[i + 1, j] <- v))
        a

    let private colLetter (c: int) =
        let rec go n acc = if n <= 0 then acc else go ((n - 1) / 26) (string (char (int 'A' + (n - 1) % 26)) + acc)
        go c ""

    /// Write the import to the workbook's "RFEM Data" sheet (created hidden if needed) and point the names
    /// RFEM_Units, RFEM_UnitList, RFEM_Combos, RFEM_Forces, RFEM_Defl and RFEM_Info at the new tables.
    let write (wb: Workbook) (r: RfemImportResult) =
        let ws =
            let existing =
                [ for o in (wb.Worksheets :> Collections.IEnumerable) do
                      match o with
                      | :? Worksheet as w when w.Name = dataSheetName -> yield w
                      | _ -> () ]
            match existing with
            | w :: _ -> w
            | [] ->
                let last = wb.Worksheets.[wb.Worksheets.Count] :?> Worksheet
                let w = wb.Worksheets.Add(After = last) :?> Worksheet
                w.Name <- dataSheetName
                w
        ws.Cells.ClearContents() |> ignore
        let deleteName (name: string) =
            try
                wb.Names.Item(box name, Type.Missing, Type.Missing).Delete()
            with _ ->
                ()
        let put (col: int) (name: string) (header: string list) (rows: obj list list) =
            let a = toArray header rows
            let c1, c2 = colLetter col, colLetter (col + header.Length - 1)
            let last = Array2D.length1 a
            ws.Range(sprintf "%s1:%s%d" c1 c2 last, Type.Missing).Value2 <- a
            ws.Range(sprintf "%s1:%s1" c1 c2, Type.Missing).Font.Bold <- true
            deleteName name
            wb.Names.Add(Name = name, RefersTo = sprintf "='%s'!$%s$1:$%s$%d" dataSheetName c1 c2 last) |> ignore
            col + header.Length + 1
        let infoRows =
            [ [ box "Model"; box r.Model ]
              // leading apostrophe: kept as text (Excel would otherwise turn it into a date serial number,
              // which the tab then shows as 46366.61...)
              [ box "Imported"; box ("'" + DateTime.Now.ToString("dd MMM yyyy HH:mm")) ]
              [ box "Address"; box address ] ]
            @ (r.Log |> List.map (fun l -> [ box "Note"; box l ]))
        let c1 = put 1 "RFEM_Info" [ "Item"; "Value" ] infoRows
        let c2 = put c1 "RFEM_Units" RfemImport.unitsHeader (RfemImport.unitRows r)
        // unit list for the tabs' drop-downs (no header)
        let n = r.Units.Length
        deleteName "RFEM_UnitList"
        wb.Names.Add(Name = "RFEM_UnitList", RefersTo = sprintf "='%s'!$%s$2:$%s$%d" dataSheetName (colLetter c1) (colLetter c1) (max 2 (n + 1))) |> ignore
        let c3 = put c2 "RFEM_Combos" RfemImport.combosHeader (RfemImport.comboRows r)
        let c4 = put c3 "RFEM_Forces" RfemImport.forcesHeader (RfemImport.forceRows r)
        put c4 "RFEM_Defl" RfemImport.deflHeader (RfemImport.deflRows r) |> ignore
        ws.Visible <- XlSheetVisibility.xlSheetHidden

    /// OAR > Import from RFEM
    let importToActiveWorkbook (app: Application) (status: string -> unit) =
        let wb = app.ActiveWorkbook
        if isNull wb then failwith "open the job workbook first"
        app.Cursor <- XlMousePointer.xlWait
        try
            let r = read (fun s -> status ("Import from RFEM – " + s))
            app.ScreenUpdating <- false
            try
                write wb r
            finally
                app.ScreenUpdating <- true
            app.CalculateFull()
            let notes = if r.Log.IsEmpty then "" else sprintf " – %d note(s) on the RFEM Data sheet" r.Log.Length
            sprintf "Import from RFEM – %d design units, %d combinations (%d ULS, %d SLS)%s"
                r.Units.Length r.Combos.Length
                (r.Combos |> List.filter (fun c -> c.Class = "ULS") |> List.length)
                (r.Combos |> List.filter (fun c -> c.Class = "SLS") |> List.length)
                notes
        finally
            app.Cursor <- XlMousePointer.xlDefault
