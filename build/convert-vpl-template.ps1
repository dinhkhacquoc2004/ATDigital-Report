param([switch]$InspectOnly)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$inputPath = Join-Path $repoRoot 'work\VPL\Historian_VPL_GD2.xls'
$outputPath = Join-Path $repoRoot 'Repository\Settings\Templates\VPL_Template.xlsx'
$referencePath = Join-Path $repoRoot 'work\VPL\Historian_reference.xlsx'
$excel = New-Object -ComObject Excel.Application
$excel.Visible = $false
$excel.DisplayAlerts = $false
$excel.AutomationSecurity = 3
$workbook = $null
try {
    $workbook = $excel.Workbooks.Open($inputPath, 0, $true)
    $excel.Calculation = -4135
    $layout = @()
    foreach ($sheet in $workbook.Worksheets) {
        $cells = @()
        if ($sheet.Name -in @('132','432','TUC42','402','472','474')) {
            for ($row=7; $row -le 14; $row++) {
                for ($col=1; $col -le 20; $col++) {
                    $cell = $sheet.Cells.Item($row,$col)
                    if ($null -ne $cell.Value2) { $cells += [pscustomobject]@{Cell=$cell.Address($false,$false); Value=$cell.Text; Formula=$cell.Formula} }
                }
            }
        }
        $layout += [pscustomobject]@{Sheet=$sheet.Name; Visible=$sheet.Visible; UsedRows=$sheet.UsedRange.Rows.Count; Cells=$cells}
    }
    $layout | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $repoRoot 'work\VPL\excel-layout.json') -Encoding UTF8
    if ($InspectOnly) {
        $workbook.SaveAs($referencePath, 51)
    } else {
        for ($i=$workbook.Worksheets.Count; $i -ge 1; $i--) {
            $sheet = $workbook.Worksheets.Item($i)
            if ($sheet.Name -notin @('132','432','TUC42','402','472','474')) { $sheet.Delete(); continue }
            # Keep the first data row's format as the template style. Remove all historic content.
            $last = [Math]::Max(14, $sheet.UsedRange.Row + $sheet.UsedRange.Rows.Count - 1)
            $sheet.Range("14:$last").ClearContents() | Out-Null
            if ($last -gt 14) { $sheet.Range("15:$last").Delete() | Out-Null }
            $sheet.Visible = -1
            $sheet.Range('D8').MergeArea.ClearContents() | Out-Null
            $sheet.Range('H8').MergeArea.ClearContents() | Out-Null
            $sheet.Range('S8').MergeArea.ClearContents() | Out-Null
            $realColumn = if ($sheet.Name -eq '132') { 'S' } else { 'Q' }
            $sheet.Range("${realColumn}13").Value2 = 'RealTS'
            $sheet.Columns.Item($realColumn).Hidden = $false
            $sheet.Columns.Item($realColumn).ColumnWidth = 24
            $sheet.PageSetup.PrintTitleRows = '$7:$13'
        }
        # Old names/links refer to the removed EUROPLAST reports, never to VPL data.
        for ($i=$workbook.Names.Count; $i -ge 1; $i--) { $workbook.Names.Item($i).Delete() }
        $links = $workbook.LinkSources(1)
        if ($links) { foreach ($link in $links) { $workbook.BreakLink($link,1) } }
        New-Item -ItemType Directory -Force -Path (Split-Path $outputPath) | Out-Null
        $excel.CalculateFullRebuild()
        $workbook.SaveAs($outputPath, 51)
    }
} finally {
    if ($workbook) { $workbook.Close($false) }
    $excel.Quit()
    [Runtime.InteropServices.Marshal]::FinalReleaseComObject($excel) | Out-Null
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
}
Write-Output 'Excel conversion completed; layout recorded in work/VPL/excel-layout.json.'
