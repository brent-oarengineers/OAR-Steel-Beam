/// OAR > Subdivide: the small dialog that asks how to fill an RFEM tab's restraints table with equally spaced
/// restraints (e.g. fly braces). The table is then edited as usual.
namespace OAR.Steel.Excel

open System
open System.Drawing
open System.Windows.Forms

module SubdivideDialog =

    /// What the user picked
    type Choice =
        { N: int
          /// "" = no restraint on that flange
          Top: string
          Bottom: string
          ProvidedBy: string
          Replace: bool }

    let private codes = [| "F"; "P"; "L"; "C"; "–" |]

    /// Ask for n, the flange codes and what provides the restraint. `length` in mm. None if cancelled.
    let ask (length: float) : Choice option =
        use form =
            new Form(
                Text = "OAR Steel – Subdivide restraints",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                ShowInTaskbar = false,
                TopMost = true,
                StartPosition = FormStartPosition.CenterScreen,
                Font = SystemFonts.MessageBoxFont,
                ClientSize = Size(380, 262)
            )
        let addLabel (text: string) (y: int) =
            form.Controls.Add(new Label(Text = text, Location = Point(14, y + 3), AutoSize = true))
        let combo (selected: string) (y: int) =
            let c = new ComboBox(DropDownStyle = ComboBoxStyle.DropDownList, Location = Point(190, y), Width = 70)
            c.Items.AddRange(codes |> Array.map box)
            c.SelectedItem <- box selected
            form.Controls.Add c
            c

        addLabel "Number of equal segments, n" 14
        let nBox = new NumericUpDown(Minimum = 2m, Maximum = 39m, Value = 6m, Location = Point(190, 14), Width = 70)
        form.Controls.Add nBox
        let preview = new Label(Location = Point(14, 42), AutoSize = true, ForeColor = Color.DimGray)
        form.Controls.Add preview
        addLabel "Top flange" 70
        let top = combo "L" 70
        addLabel "Bottom flange" 100
        let bottom = combo "L" 100
        addLabel "Restraint provided by" 130
        let by = new TextBox(Text = "Fly brace", Location = Point(190, 130), Width = 170)
        form.Controls.Add by
        let replace =
            new CheckBox(Text = "Replace the intermediate rows already in the table", Checked = true, Location = Point(14, 164), AutoSize = true)
        form.Controls.Add replace
        form.Controls.Add(
            new Label(
                Text = "The end rows are kept. Edit the table afterwards as needed (no undo).",
                Location = Point(14, 188),
                AutoSize = true,
                ForeColor = Color.DimGray
            )
        )
        let ok = new Button(Text = "Fill table", DialogResult = DialogResult.OK, Location = Point(196, 222), Width = 82)
        let cancel = new Button(Text = "Cancel", DialogResult = DialogResult.Cancel, Location = Point(284, 222), Width = 82)
        form.Controls.Add ok
        form.Controls.Add cancel
        form.AcceptButton <- ok
        form.CancelButton <- cancel

        let update () =
            let n = int nBox.Value
            preview.Text <-
                sprintf "%d restraints at %s mm centres   (L = %s mm)" (n - 1) ((length / float n).ToString("#,0")) (length.ToString("#,0"))
        nBox.ValueChanged.Add(fun _ -> update ())
        update ()

        if form.ShowDialog() = DialogResult.OK then
            let code (c: ComboBox) =
                match c.SelectedItem with
                | :? string as s when s <> "–" -> s
                | _ -> ""
            Some
                { N = int nBox.Value
                  Top = code top
                  Bottom = code bottom
                  ProvidedBy = by.Text.Trim()
                  Replace = replace.Checked }
        else
            None
