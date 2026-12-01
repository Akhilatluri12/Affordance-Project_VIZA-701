#!/usr/bin/env python3
"""
Pastes a session's trial file (individual_measurements.csv) into a COPY of the data workbook, the way a person would:
the CSV's data rows go into "Individual Measurements" from row 2 (columns A..AH, values only). The Summary sheet is left
as it is, so its formulas compute from the pasted rows when the copy is opened in a spreadsheet app.

Usage:
    python3 paste_into_workbook.py <workbook.xlsx> <individual_measurements.csv> <output.xlsx>

Existing data rows in the copy are cleared first. Needs openpyxl.
"""
import csv
import sys

import openpyxl


def main(argv):
    if len(argv) != 4:
        print(__doc__)
        return 2
    src, trial_csv, out = argv[1:]
    wb = openpyxl.load_workbook(src)
    ws = wb["Individual Measurements"]
    for row in ws.iter_rows(min_row=2, max_row=ws.max_row, max_col=34):
        for c in row:
            c.value = None
    with open(trial_csv, newline="", encoding="utf-8") as f:
        rows = list(csv.reader(f))
    header = [c.value for c in ws[1][:34]]
    if rows[0] != header:
        print("Header of the trial file does not match the workbook:\n", rows[0], "\n", header)
        return 1
    for r, values in enumerate(rows[1:], start=2):
        for c, v in enumerate(values, start=1):
            if v == "":
                continue
            try:
                ws.cell(r, c).value = int(v) if v.lstrip("-").isdigit() else float(v)
            except ValueError:
                ws.cell(r, c).value = v
    wb.save(out)
    print(f"Pasted {len(rows) - 1} rows into {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
