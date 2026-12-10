# Builds the OAR RFEM steel member calc template (openpyxl), in the house style of the steel beam sheet.
# Usage: python template/build_rfem_template.py "template/OAR - RFEM Steel Member Design.xlsx" template/assets/oar-logo.png [preview.json]
#
# One tab per RFEM design unit (member set MS# or member M#). The data comes from OAR > Import from RFEM,
# which writes the hidden "RFEM Data" sheet and the names RFEM_Info, RFEM_Units, RFEM_UnitList, RFEM_Combos,
# RFEM_Forces and RFEM_Defl. The tab's results come from OAR.RFEMRESULTS (key | value | unit, spilled in the
# hidden helper columns W:Y) and OAR.RFEMSEGMENTS (segment table).
# preview.json (optional): static results written in place of the two functions, for a layout preview only.

import json
import os
import re
import shutil
import sys
import zipfile

from openpyxl import Workbook
from openpyxl.drawing.image import Image as XLImage
from openpyxl.formatting.rule import CellIsRule, DataBarRule, FormulaRule
from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
from openpyxl.workbook.defined_name import DefinedName
from openpyxl.worksheet.datavalidation import DataValidation
from openpyxl.worksheet.formula import ArrayFormula
from openpyxl.worksheet.pagebreak import Break

OUT = sys.argv[1]
LOGO = sys.argv[2]
PREVIEW = json.load(open(sys.argv[3])) if len(sys.argv) > 3 else None

# ---------------- house style ----------------
F = "Arial"; GREEN = "465A52"; GREY = "595959"; TEXT = "262626"; IN_FILL = "F3EEE9"; CALC_FILL = "E6ECE9"
HDR_FILL = "DCD5CF"; RULE = "B8ADA5"; HAIR = "8C8C8C"; BAR = "9DB3A9"; RED = "C00000"; AMBER = "B7791F"; FAIL_FILL = "F6E1E1"
def font(sz=9, b=False, i=False, color=TEXT): return Font(name=F, size=sz, bold=b, italic=i, color=color)
hair = Side(style="hair", color=HAIR); BOX = Border(left=hair, right=hair, top=hair, bottom=hair)
UNDER = Border(bottom=Side(style="thin", color=RULE)); fill = lambda c: PatternFill("solid", fgColor=c)
CEN = Alignment(horizontal="center", vertical="center"); LEFT = Alignment(horizontal="left", vertical="center")
RIGHT = Alignment(horizontal="right", vertical="center")
COLS = {"A": 1.5, "B": 8, "C": 9, "D": 26, "E": 10, "F": 10, "G": 11, "H": 10, "I": 10, "J": 11, "K": 7}

wb = Workbook()
ws = wb.active
ws.title = "B1"
ws.sheet_view.showGridLines = False
ws.sheet_properties.tabColor = GREEN
for k, v in COLS.items(): ws.column_dimensions[k].width = v
for r in range(1, 5): ws.row_dimensions[r].height = 17
ws.row_dimensions[5].height = 6; ws.row_dimensions[6].height = 22; ws.row_dimensions[7].height = 14
img = XLImage(LOGO); img.width, img.height = 282, 40; ws.add_image(img, "B1")

def lab(ref, t): c = ws[ref]; c.value = t; c.font = font(7, color=GREY); c.alignment = RIGHT
def box(ref, v=None, al=CEN, nf=None, merge=None):
    if merge: ws.merge_cells(merge)
    c = ws[ref]; c.value = v; c.font = font(9, color="000000"); c.alignment = al
    for row in (ws[merge] if merge else ((c,),)):
        for x in row: x.border = BOX; x.fill = fill(IN_FILL)
    if nf: c.number_format = nf
def heading(r, text, sz=10, last="K"):
    ws.row_dimensions[r].height = 20 if sz == 10 else 14
    c = ws[f"B{r}"]; c.value = text; c.font = font(sz, True, color=GREEN)
    for x in ws[f"B{r}:{last}{r}"][0]: x.border = UNDER
def note(r, text): c = ws[f"B{r}"]; c.value = text; c.font = font(7, i=True, color=GREY)
def label(ref, text, sz=9, al=LEFT, color=TEXT, b=False, i=False):
    c = ws[ref]; c.value = text; c.font = font(sz, b, i, color); c.alignment = al; return c
def unit(ref, text, al=LEFT): return label(ref, text, 9, al, GREY)
def inp(ref, v=None, nf=None, al=CEN):
    c = ws[ref]; c.value = v; c.font = font(9, color="000000"); c.fill = fill(IN_FILL); c.border = BOX; c.alignment = al
    if nf: c.number_format = nf
    return c
def calc(ref, f, nf=None, al=CEN):
    c = ws[ref]; c.value = f; c.font = font(9); c.fill = fill(CALC_FILL); c.border = BOX; c.alignment = al
    if nf: c.number_format = nf
    return c
def table_header(r, items, boxed=False):
    for ref, t in items:
        if ":" in ref: ws.merge_cells(ref)
        for row in (ws[ref] if ":" in ref else ((ws[ref],),)):
            for x in row:
                x.fill = fill(HDR_FILL)
                if boxed: x.border = BOX
        c = ws[ref.split(":")[0]]; c.value = t; c.font = font(8, True); c.alignment = Alignment(horizontal="center", vertical="center", wrap_text=True)
    ws.row_dimensions[r].height = 16
def status_cf(rng):
    ws.conditional_formatting.add(rng, CellIsRule(operator="equal", formula=['"NG"'], fill=PatternFill(bgColor=RED), font=Font(color="FFFFFF", bold=True)))
    ws.conditional_formatting.add(rng, CellIsRule(operator="equal", formula=['"OK"'], font=Font(color=GREEN, bold=True)))
def util_cf(rng, first):
    ws.conditional_formatting.add(rng, DataBarRule(start_type="num", start_value=0, end_type="num", end_value=1, color=BAR, showValue=True))
    ws.conditional_formatting.add(rng, FormulaRule(formula=[f"AND(ISNUMBER({first}),{first}>1)"], font=Font(color=RED, bold=True)))

# ---------------- header block ----------------
lab("F1", "JOB No."); box("G1", "26-000"); lab("H1", "DATE"); box("I1", None, nf="dd-mmm-yy", merge="I1:K1")
lab("F2", "PROJECT"); box("G2", "Project name / address", LEFT, merge="G2:K2")
lab("F3", "MEMBER"); box("G3", "B1"); lab("H3", "LOCATION"); box("I3", None, LEFT, merge="I3:K3")
lab("F4", "BY"); box("G4", "BO"); lab("H4", "CHECKED"); box("I4", None, merge="I4:K4")
label("B4", "OAR Consulting Engineers Pty Ltd  ·  22 Martin Street, Nerang QLD 4211  ·  (07) 5527 2288", 7, LEFT, GREY)
ws.merge_cells("B6:K6"); c = ws["B6"]
c.value = '="STEEL MEMBER DESIGN (RFEM)  –  "&IF(G3="","(ref)",G3)&IF(I3="","","  ·  "&I3)'
c.font = font(11, True, color="FFFFFF"); c.alignment = LEFT
for x in ws["B6:K6"][0]: x.fill = fill(GREEN)
label("B7", "Copy this tab for additional members. One RFEM design unit (member set MS# or member M#) per tab.", 7, LEFT, GREY, i=True)
lab("H7", "Legend:")
c = ws["I7"]; c.value = "Input"; c.font = font(7, color="000000"); c.fill = fill(IN_FILL); c.border = BOX; c.alignment = CEN
c = ws["J7"]; c.value = "Calculated"; c.font = font(7); c.fill = fill(CALC_FILL); c.border = BOX; c.alignment = CEN
label("L1", '=IFERROR("calculated with "&OAR.VERSION(),"OAR Steel add-in not loaded")', 7, LEFT, GREY, i=True)

# ---------------- helper area (hidden, not printed): OAR.RFEMRESULTS spill ----------------
U_ROW = 30; SEC_OVR = 31; GR_OVR = 32
R_FIRST, R_LAST = 49, 88           # restraint rows
FB = R_LAST + 4                    # factor box header row
ARGS = (f"$E${U_ROW},$E${SEC_OVR},$E${GR_OVR},RFEM_Units,RFEM_Forces,RFEM_Defl,"
        f"$B${R_FIRST}:$J${R_LAST},$E${FB+1}:$F${FB+4},$E$37,$E$38,$E$39,$E$40,$E$41")
RES = "W6"
for col, w in (("W", 14), ("X", 30), ("Y", 10)): ws.column_dimensions[col].width = w
label("W5", "OAR.RFEMRESULTS (not printed)", 7, LEFT, GREY, i=True)
if PREVIEW:
    for i, (k, v, u) in enumerate(PREVIEW["results"]):
        ws[f"W{6+i}"] = k; ws[f"X{6+i}"] = v; ws[f"Y{6+i}"] = u
else:
    ws[RES] = ArrayFormula(RES, f"=OAR.RFEMRESULTS({ARGS})")
for col in ("W", "X", "Y"):
    ws.column_dimensions[col].hidden = True
def R(key, dflt='""'):
    return f'IFERROR(INDEX($X$6:$X$200,MATCH("{key}",$W$6:$W$200,0)),{dflt})'
ERR = 'LEFT($W$6,5)="#OAR!"'

# ---------------- design summary ----------------
heading(8, "Design Summary")
label("B9", "Adopted section", 7, LEFT, GREY); label("F9", "Max utilisation", 7, LEFT, GREY); label("I9", "Status", 7, LEFT, GREY)
ws.merge_cells("B10:D10"); c = ws["B10"]; c.value = f"={R('section')}"; c.font = font(12, True, color=GREEN)
ws.merge_cells("F10:G10"); c = ws["F10"]; c.value = '=IF(COUNT(I15:I26)=0,"–",MAX(I15:I26))'
c.font = font(12, True, color=GREEN); c.number_format = "0%"; c.alignment = LEFT
ws.merge_cells("I10:K10"); c = ws["I10"]
c.value = (f'=IF({ERR},"CHECK INPUTS",IF(COUNT(I15:I26)=0,"PENDING",IF(COUNTIF(J15:J26,"NG")>0,"FAIL",'
           f'IF({R("overridden",0)}=1,"PASS – RE-RUN RFEM","PASS"))))')
c.font = font(11, True, color=GREY); c.alignment = CEN
for x in ws["I10:K10"][0]: x.border = BOX
ws.conditional_formatting.add("I10:K10", FormulaRule(formula=['$I$10="PASS – RE-RUN RFEM"'], fill=PatternFill(bgColor="FBF0DC"), font=Font(color=AMBER, bold=True)))
ws.conditional_formatting.add("I10:K10", FormulaRule(formula=['$I$10="PASS"'], fill=PatternFill(bgColor=CALC_FILL), font=Font(color=GREEN, bold=True)))
ws.conditional_formatting.add("I10:K10", FormulaRule(formula=['OR($I$10="FAIL",$I$10="CHECK INPUTS")'], fill=PatternFill(bgColor=FAIL_FILL), font=Font(color=RED, bold=True)))
ws.row_dimensions[10].height = 20
label("B11", f'=IF({ERR},MID($W$6,7,200),"Unit "&$E${U_ROW}&"  ·  L = "&TEXT({R("L",0)},"0.000")&" m  ·  Grade "&{R("grade")}&"  ·  "&{R("restraints",0)}&" restraint points")', 7, LEFT, GREY)
label("F11", '=IF(COUNT(I15:I26)=0,"Governs: –","Governs: "&INDEX(D15:D26,MATCH(MAX(I15:I26),I15:I26,0)))', 7, LEFT, GREY)
label("B12", f'=IF({R("overridden",0)}=1,"Section overridden ("&{R("rfemSection")}&" in RFEM): forces are RFEM\'s for its section and the deflection '
             f'check is withheld – change the section in RFEM and re-run to confirm.","")', 7, LEFT, RED, i=True)

# ---------------- checks table ----------------
table_header(13, [("B13:C13", "Check"), ("D13", "Basis"), ("E13", "Actual"), ("F13", "Limit"),
                  ("G13", "Unit"), ("H13", "CO · x"), ("I13", "Utilisation"), ("J13:K13", "Status")])
checks = [
    (14, "Strength", None, None, None),
    (15, "M* / φMsx", "Section moment, Cl 5.2", "msx", "kN·m"),
    (16, "M* / φMbx", "Bending – top flange (sagging)", "mbtop", "kN·m"),
    (17, "M* / φMbx", "Bending – bottom flange (hogging)", "mbbot", "kN·m"),
    (18, "V* / φVv", "Shear, Cl 5.11", "shear", "kN"),
    (19, "N*c / φNc", "Compression member, Cl 6.3", "comp", "kN"),
    (20, "N*t / φNt", "Tension (gross yield), Cl 7.2", "tens", "kN"),
    (21, "8.3", "Combined section, Cl 8.3", "c83", "–"),
    (22, "8.4.2", "Combined in-plane, Cl 8.4.2", "c842", "–"),
    (23, "8.4.4", "Combined out-of-plane, Cl 8.4.4", "c844", "–"),
    (24, "8.4.5", "Combined biaxial, Cl 8.4.5", "c845", "–"),
    (25, "Serviceability", None, None, None),
    (26, "δ / δlim", "Deflection, SLS (rel. to unit ends)", "defl", "mm"),
]
for r, sym, basis, key, u in checks:
    if basis is None:
        heading(r, sym, sz=8); continue
    ws.merge_cells(f"B{r}:C{r}"); label(f"B{r}", sym, 9, CEN)
    label(f"D{r}", basis, 8, LEFT, GREY)
    NUMR = lambda k: f'=IF(ISNUMBER({R(k)}),{R(k)},"")'
    calc(f"E{r}", NUMR(key + '.actual'), "0.0")
    calc(f"F{r}", NUMR(key + '.limit'), "0.0")
    unit(f"G{r}", u, CEN)
    c = calc(f"H{r}", f"={R(key + '.where')}"); c.font = font(7); c.alignment = Alignment(horizontal="center", vertical="center", shrink_to_fit=True)
    calc(f"I{r}", NUMR(key + '.util'), "0%")
    ws.merge_cells(f"J{r}:K{r}")
    c = ws[f"J{r}"]
    c.value = (f'=IF(ISNUMBER(I{r}),IF(I{r}<=1,"OK","NG"),IF({R("overridden",0)}=1,"RE-RUN RFEM","–"))' if key == "defl"
               else f'=IF(ISNUMBER(I{r}),IF(I{r}<=1,"OK","NG"),"–")')
    c.font = font(9); c.alignment = CEN
    ws.row_dimensions[r].height = 14
status_cf("J15:K26"); util_cf("I15:I26", "I15")
ws.conditional_formatting.add("J26:K26", CellIsRule(operator="equal", formula=['"RE-RUN RFEM"'], font=Font(color=AMBER, bold=True)))
note(27, "Forces are RFEM's (run the ULS combinations second-order with member divisions, so P-δ is included). "
         "kl from the factor box by critical flange.")

# ---------------- inputs: RFEM member ----------------
heading(29, "RFEM Member")
label(f"B{U_ROW}", "Design unit (MS# member set, M# member)")
inp(f"E{U_ROW}", None)
dv = DataValidation(type="list", formula1="=RFEM_UnitList", allow_blank=True)
dv.error = "Pick a unit from the RFEM import (OAR > Import from RFEM)"; ws.add_data_validation(dv); dv.add(f"E{U_ROW}")
label(f"B{SEC_OVR}", "Section override (blank = from RFEM)"); inp(f"E{SEC_OVR}")
label(f"B{GR_OVR}", "Grade override (blank = from RFEM)"); inp(f"E{GR_OVR}")
# section override dropdown: the sections of the RFEM section's family (UB, UC, WB, PFC, RHS, SHS) from
# OAR.SECTIONLIST in hidden column Z, with every section in hidden column AA if the add-in isn't loaded.
# Another family can still be typed in (warning only).
import csv as _csv, os as _os
_rows = [l for l in open(_os.path.join(_os.path.dirname(_os.path.abspath(__file__)), "..", "src", "OAR.Steel.Core", "Data", "sections.csv"),
                         encoding="utf-8") if l.strip() and not l.startswith("#")]
_all = [r["Designation"] for r in _csv.DictReader(_rows)]
label("Z5", "Sections (OAR.SECTIONLIST)", 7, LEFT, GREY, i=True)
label("AA5", "All sections (fallback)", 7, LEFT, GREY, i=True)
_fam = f'TRIM(LEFT($H${U_ROW},FIND(" ",$H${U_ROW}&" ")-1))'
if not PREVIEW:
    ws["Z6"] = ArrayFormula("Z6", f'=OAR.SECTIONLIST(IF(ISNUMBER(MATCH({_fam},{{"UB","UC","WB","PFC","RHS","SHS"}},0)),{_fam},""))')
for i_, d_ in enumerate(_all):
    ws[f"AA{6+i_}"] = d_
_fb = f"$AA$6:$AA${5+len(_all)}"
dv_sec = DataValidation(type="list", allow_blank=True, showErrorMessage=True, errorStyle="warning",
                        formula1=f"IF(ISERROR($Z$6),{_fb},OFFSET($Z$6,0,0,MAX(1,COUNTA($Z$6:$Z$400)),1))",
                        errorTitle="Section override", error="Not in the list for this section family – check the designation (e.g. 410UB59.7).")
ws.add_data_validation(dv_sec); dv_sec.add(f"E{SEC_OVR}")
dv_gr = DataValidation(type="list", formula1='"250,300,350,400,450"', allow_blank=True)
ws.add_data_validation(dv_gr); dv_gr.add(f"E{GR_OVR}")
for col, w in (("Z", 12), ("AA", 12)):
    ws.column_dimensions[col].width = w
    ws.column_dimensions[col].hidden = True
label(f"B33", "RFEM members (in order)"); calc("E33", f"={R('members')}")
UNIT_COL = lambda n: f'IFERROR(INDEX(RFEM_Units,MATCH($E${U_ROW},INDEX(RFEM_Units,0,1),0),{n}),"")'
props = [(U_ROW, "RFEM section", f"={UNIT_COL(4)}", None), (SEC_OVR, "RFEM grade", f"={UNIT_COL(5)}", None),
         (GR_OVR, "Member type", f"={UNIT_COL(6)}", None), (33, "Length L", f"={UNIT_COL(7)}", "m")]
for r, lab_, f, u in props:
    label(f"G{r}", lab_, 9, RIGHT)
    if u:
        calc(f"H{r}", f, "0.000"); unit(f"I{r}", u)
    else:
        ws.merge_cells(f"H{r}:K{r}"); calc(f"H{r}", f, al=LEFT)
        for x in ws[f"H{r}:K{r}"][0]: x.border = BOX; x.fill = fill(CALC_FILL)
label("B34", "RFEM model / imported")
ws.merge_cells("E34:K34")
calc("E34", '=IFERROR(INDEX(RFEM_Info,2,2)&"  ·  imported "&INDEX(RFEM_Info,3,2),"not imported – OAR > Import from RFEM")', al=LEFT)
for x in ws["E34:K34"][0]: x.border = BOX; x.fill = fill(CALC_FILL)

# ---------------- inputs: design parameters ----------------
heading(36, "Design Parameters")
params = [
    (37, "Deflection limit  L /", 250, "", "SLS combinations, relative to the unit ends", None),
    (38, "Absolute deflection limit (optional)", None, "mm", "blank = none", None),
    (39, "Compression le,x (major axis)", None, "m", "blank = L", "0.000"),
    (40, "Compression le,y (minor axis)", None, "m", "blank = largest restraint spacing (either flange)", "0.000"),
    (41, "αb override, Table 6.3.3", None, "", "blank = by section (hot-rolled UB/UC 0)", "0.0"),
]
for r, lab_, v, u, nt, nf in params:
    label(f"B{r}", lab_); inp(f"E{r}", v, nf); unit(f"F{r}", u); label(f"H{r}", nt, 7, LEFT, GREY)
ws.row_breaks.append(Break(id=42))

# ---------------- inputs: lateral restraints (as the steel beam sheet) ----------------
heading(44, "Lateral Restraints (AS 4100 Cl. 5.4)")
note(45, "Restraint type at each cross-section, per flange: F, P, L, U or C (– = none). x in mm from unit end 1 "
         "(start of the member set). C = continuously restrained to the next row on that flange.")
note(46, "Unit ends are the RFEM end nodes, defaulted F / F – change them to suit (U at a free cantilever tip). kt from the restraints; "
         "kl and kr from the factor box. OAR > Subdivide fills the table with equally spaced restraints (e.g. 6 segments = 5 fly braces).")
table_header(48, [(f"{c}48", t) for c, t in zip("BCDEFGHIJ", ["x (mm)", "Ref", "Restraint provided by", "Top flange",
                  "Bottom fl.", "αm top →", "αm bot. →", "kl top →", "kl bot. →"])], boxed=True)
dvc = DataValidation(type="list", formula1='"F,P,L,U,C,–"', allow_blank=True); ws.add_data_validation(dvc)
for i in range(R_LAST - R_FIRST + 1):
    r = R_FIRST + i
    inp(f"B{r}", 0 if i == 0 else (f"=IFERROR(ROUND({UNIT_COL(7)}*1000,0),\"\")" if i == 1 else None), "#,##0")
    inp(f"C{r}", ["End 1", "End 2"][i] if i < 2 else None)
    inp(f"D{r}", ["RFEM node (end 1)", "RFEM node (end 2)"][i] if i < 2 else None, al=LEFT)
    for col in "EF":
        inp(f"{col}{r}", "F" if i < 2 else None); dvc.add(f"{col}{r}")
    for col in "GHIJ":
        inp(f"{col}{r}", None, "0.00")
    ws.row_dimensions[r].height = 14
note(R_LAST + 1, "Rows in any order (sorted by x); up to 40 restraint points. αm / kl → override that flange's segment "
                 "from this row to the next restraint on that flange (flagged * in the output).")
note(R_LAST + 2, "Blank overrides: αm by Cl 5.6.1.1(a)(iii) from the RFEM moment diagram, kl from the factor box.")
table_header(FB, [(f"D{FB}", "Factor"), (f"E{FB}", "Top / load ↓"), (f"F{FB}", "Bottom / load ↑")], boxed=True)
dvy = DataValidation(type="list", formula1='"Yes,No"'); ws.add_data_validation(dvy)
for k, (f_, top_, bot_, nt, nf) in enumerate([
        ("kl", 1.4, 1.0, "kl by critical flange: top (sagging) | bottom (hogging), Table 5.6.3(2)", "0.00"),
        ("kr", 1.0, 1.0, "kr per flange, Table 5.6.3(3)", "0.00"),
        ("Continuous", "No", "No", "Yes = flange continuously restrained: φMb = φMsx", None),
        ("kl free tip", 2.0, 1.0, "kl for a free (U) cantilever tip", "0.00")]):
    r = FB + 1 + k
    label(f"D{r}", f_, 9, CEN); inp(f"E{r}", top_, nf); inp(f"F{r}", bot_, nf)
    if f_ == "Continuous": dvy.add(f"E{r}"); dvy.add(f"F{r}")
    label(f"G{r}", nt, 7, LEFT, GREY); ws.row_dimensions[r].height = 14
note(FB + 5, "RFEM gives no load positions, so kl is taken by the critical flange: the top flange value where the moment sags, the bottom where it hogs.")
PB = FB + 6
ws.row_breaks.append(Break(id=PB))

# ---------------- calculations (page 3) ----------------
r = PB + 1
def rows_block(title, notes_, items):
    global r
    heading(r, title); r += 1
    for n_ in notes_: note(r, n_); r += 1
    for sym, desc, key, u, nf in items:
        ws.merge_cells(f"B{r}:C{r}"); label(f"B{r}", sym, 9, CEN)
        label(f"D{r}", desc, 8, LEFT, GREY); calc(f"E{r}", f"={R(key)}", nf); unit(f"F{r}", u)
        ws.row_dimensions[r].height = 14; r += 1
    r += 1
rows_block("Section Properties & Section Capacities",
           ["OAR section library (matched to the RFEM section name, or the override). φ = 0.9."],
           [("fy", "Yield stress, Table 2.1", "fy", "MPa", "0"),
            ("Zex", "Effective section modulus, Cl 5.2", "Zex", "mm³ x10³", "0.0"),
            ("φMsx", "φ·fy·Zex", "phiMsx", "kN·m", "0.0"),
            ("Zey", "Effective modulus, minor axis", "Zey", "mm³ x10³", "0.0"),
            ("φMsy", "φ·fy·Zey", "phiMsy", "kN·m", "0.0"),
            ("φVv", "Shear capacity, Cl 5.11", "phiVv", "kN", "0.0"),
            ("kf", "Form factor, Cl 6.2", "kf", "–", "0.000"),
            ("φNs", "φ·kf·An·fy", "phiNs", "kN", "0"),
            ("φNt", "φ·Ag·fy (gross yield only)", "phiNt", "kN", "0")])

heading(r, "Member Moment Capacity – Segments (Cl 5.6)"); r += 1
note(r, "Each flange's segments between its restraints; governing ULS combination per segment. αm Cl 5.6.1.1(a)(iii) from the RFEM diagram,"); r += 1
note(r, "αs Cl 5.6.1.1, Le = kt·kl·kr·Ls, φMb = φ·αm·αs·Ms ≤ φMs. Top flange checked where the moment sags, bottom where it hogs."); r += 1
table_header(r, [(f"B{r}", "Combo"), (f"C{r}", "Segment (m)"), (f"D{r}", "Flange · ends"), (f"E{r}", "Le (m)"),
                 (f"F{r}", "αm"), (f"G{r}", "αs"), (f"H{r}", "φMb (kN·m)"), (f"I{r}", "M* (kN·m)"), (f"J{r}", "Utilisation")]); r += 1
SEG = r
if PREVIEW:
    for i, row in enumerate(PREVIEW["segments"]):
        for j, v in enumerate(row): ws.cell(SEG + i, 2 + j, v)
else:
    ws[f"B{SEG}"] = ArrayFormula(f"B{SEG}", f"=OAR.RFEMSEGMENTS({ARGS})")
NSEG = 20
for i in range(NSEG):
    rr = SEG + i
    for col, nf in zip("BCDEFGHIJ", [None, None, None, "0.000", "0.000", "0.000", "0.0", "0.0", "0%"]):
        c = ws[f"{col}{rr}"]; c.font = font(9); c.alignment = CEN
        if nf: c.number_format = nf
    ws.row_dimensions[rr].height = 14
ws.conditional_formatting.add(f"B{SEG}:J{SEG+NSEG-1}", FormulaRule(formula=[f'$B{SEG}<>""'], fill=PatternFill(bgColor=CALC_FILL), border=BOX))
util_cf(f"J{SEG}:J{SEG+NSEG-1}", f"J{SEG}")
ws.defined_names["OAR_FlexSegments"] = DefinedName("OAR_FlexSegments", localSheetId=0, attr_text=f"'B1'!$B${SEG}:$B${SEG+NSEG-1}")
# the restraints table shows its rows in use plus 2 spare (OAR Steel add-in, v0.9.5+); all empty rows hidden at print
ws.defined_names["OAR_FitRestraints"] = DefinedName("OAR_FitRestraints", localSheetId=0, attr_text=f"'B1'!$B${R_FIRST}:$J${R_LAST}")
r = SEG + NSEG
note(r, "* αm or kl overridden in the restraints table.  Rows without a segment are hidden when printed."); r += 2

rows_block("Compression Member Capacity (Cl 6.3.3)",
           ["λn = (le/r)·√kf·√(fy/250); αb Table 6.3.3(A)/(B); αc Cl 6.3.3; φNc = φ·αc·Ns ≤ φNs."],
           [("le,x", "Effective length, major axis", "lex", "m", "0.000"),
            ("λn,x", "Modified slenderness, major", "lambdanx", "–", "0.0"),
            ("αc,x", "Slenderness reduction, major", "alphacx", "–", "0.000"),
            ("φNcx", "Major axis capacity", "phiNcx", "kN", "0"),
            ("le,y", "Effective length, minor axis", "ley", "m", "0.000"),
            ("λn,y", "Modified slenderness, minor", "lambdany", "–", "0.0"),
            ("αc,y", "Slenderness reduction, minor", "alphacy", "–", "0.000"),
            ("φNcy", "Minor axis capacity", "phiNcy", "kN", "0"),
            ("αb", "Member section constant", "alphabx", "–", "0.0")])
rows_block("Combined Actions (governing station)",
           ["Checked at every station of every ULS combination, with φMbx from the segment covering the station.",
            "Mrx = Msx(1 − N*/φNs); Mix = Msx(1 − N*/φNcx); Mox = Mbx(1 − N*/φNcy); Cl 8.4.5: (Mx*/φMcx)^1.4 + (My*/φMiy)^1.4."],
           [("N*", "Axial force (compression +)", "NStar", "kN", "0.0"),
            ("Mx*", "Major axis moment", "MxStar", "kN·m", "0.0"),
            ("My*", "Minor axis moment", "MyStar", "kN·m", "0.0"),
            ("φMrx", "Reduced section capacity, Cl 8.3.2", "phiMrx", "kN·m", "0.0"),
            ("φMix", "In-plane member capacity, Cl 8.4.2.2", "phiMix", "kN·m", "0.0"),
            ("φMox", "Out-of-plane member capacity, Cl 8.4.4.1", "phiMox", "kN·m", "0.0"),
            ("φMiy", "Minor axis in-plane capacity", "phiMiy", "kN·m", "0.0")])
label(f"B{r-1}", "Gov.", 9, CEN); ws.merge_cells(f"B{r-1}:C{r-1}")
c = ws[f"D{r-1}"]; c.value = f"={R('combinedGov')}"; c.font = font(8, color=GREY)
r += 0
note(r, f'=IF({R("warnings")}="","",{R("warnings")})'); r += 2
last = r
ws.print_area = f"A1:K{last}"

# ---------------- location frame (not printed) ----------------
for col, w in zip("LMNOPQRST", (4, 8, 7, 9, 8, 9, 26, 6.5, 6.5)): ws.column_dimensions[col].width = w
c = ws["M6"]; c.value = "Member Location  (not printed)"; c.font = font(10, True, color=GREEN); c.alignment = Alignment(vertical="bottom")
for x in ws["M6:T6"][0]: x.border = UNDER
dash = Side(style="dashed", color=RULE)
for row in ws["M8:T40"]:
    for x in row:
        x.fill = fill("FAF8F6")
        x.border = Border(left=dash if x.column == 13 else None, right=dash if x.column == 20 else None,
                          top=dash if x.row == 8 else None, bottom=dash if x.row == 40 else None)
c = ws["M8"]; c.value = "Paste member location screenshot / plan extract here\n(right-click > Paste as Picture, then resize to fit this frame)"
c.font = font(9, i=True, color="A6A6A6"); c.alignment = Alignment(horizontal="center", vertical="center", wrap_text=True)
ws.merge_cells("M8:T40")

# ---------------- page setup ----------------
ws.page_setup.paperSize = 9; ws.page_setup.orientation = "portrait"; ws.sheet_properties.pageSetUpPr.fitToPage = True
ws.page_setup.fitToWidth = 1; ws.page_setup.fitToHeight = 0
ws.page_margins.left = ws.page_margins.right = ws.page_margins.top = 0.5; ws.page_margins.bottom = 0.6
for part, text in ((ws.oddFooter.left, "OAR Consulting Engineers Pty Ltd"), (ws.oddFooter.center, "&A"), (ws.oddFooter.right, "Page &P of &N")):
    part.text = text; part.font = "Arial"; part.size = 7; part.color = GREY
ws.sheet_view.selection[0].activeCell = f"E{U_ROW}"; ws.sheet_view.selection[0].sqref = f"E{U_ROW}"

# ---------------- RFEM Data sheet (empty until the first import; same layout as RfemLink.write) ----------------
ds = wb.create_sheet("RFEM Data")
blocks = [("RFEM_Info", 1, ["Item", "Value"]),
          ("RFEM_Units", 4, ["Unit", "Type", "Members ((r) = reversed)", "Section", "Grade", "Member type", "L (m)", "Set name"]),
          ("RFEM_Combos", 13, ["CO", "Name", "DS", "Design situation", "Class"]),
          ("RFEM_Forces", 19, ["Unit", "CO", "Class", "x (m)", "N (kN)", "Vy (kN)", "Vz (kN)", "Mt (kN.m)", "My (kN.m)", "Mz (kN.m)"]),
          ("RFEM_Defl", 30, ["Unit", "CO", "x (m)", "uz rel (mm)", "uy rel (mm)"])]
from openpyxl.utils import get_column_letter as gcl
for name, col, hdr in blocks:
    for j, h in enumerate(hdr):
        ds.cell(1, col + j, h).font = font(9, True)
    ws_ref = f"'RFEM Data'!${gcl(col)}$1:${gcl(col + len(hdr) - 1)}$2"
    wb.defined_names[name] = DefinedName(name, attr_text=ws_ref)
ds.cell(2, 1, "Model"); ds.cell(2, 2, "not imported – OAR > Import from RFEM")
wb.defined_names["RFEM_UnitList"] = DefinedName("RFEM_UnitList", attr_text="'RFEM Data'!$D$2:$D$2")
ds.sheet_state = "hidden"
wb.save(OUT)

# ---- mark array formulas as dynamic-array formulas (spill, no implicit intersection), as build_template.py ----
METADATA = ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n'
    '<metadata xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" '
    'xmlns:xda="http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray">'
    '<metadataTypes count="1"><metadataType name="XLDAPR" minSupportedVersion="120000" copy="1" pasteAll="1" '
    'pasteValues="1" merge="1" splitFirst="1" rowColShift="1" clearFormats="1" clearComments="1" assign="1" '
    'coerce="1" cellMeta="1"/></metadataTypes><futureMetadata name="XLDAPR" count="1"><bk><extLst>'
    '<ext uri="{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}"><xda:dynamicArrayProperties fDynamic="1" fCollapsed="0"/>'
    '</ext></extLst></bk></futureMetadata><cellMetadata count="1"><bk><rc t="1" v="0"/></bk></cellMetadata></metadata>')
if not PREVIEW:
    tmp = OUT + ".tmp"
    with zipfile.ZipFile(OUT) as zin, zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED) as zout:
        for item in zin.infolist():
            data = zin.read(item.filename)
            if item.filename.startswith("xl/worksheets/sheet"):
                txt = data.decode("utf-8")
                txt = re.sub(r'<c r="([A-Z]+[0-9]+)"((?:(?!>).)*)><f t="array"', lambda m: f'<c r="{m.group(1)}"{m.group(2)} cm="1"><f t="array"', txt)
                data = txt.encode("utf-8")
            elif item.filename == "[Content_Types].xml":
                data = data.decode("utf-8").replace("</Types>",
                    '<Override PartName="/xl/metadata.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml"/></Types>').encode("utf-8")
            elif item.filename == "xl/_rels/workbook.xml.rels":
                data = data.decode("utf-8").replace("</Relationships>",
                    '<Relationship Id="rIdMeta1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sheetMetadata" Target="metadata.xml"/></Relationships>').encode("utf-8")
            zout.writestr(item, data)
        zout.writestr("xl/metadata.xml", METADATA)
    shutil.move(tmp, OUT)
print("saved", OUT, "last row", last)
