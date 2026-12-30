param([string]$Action = "dump", [string]$Name = "", [int]$Index = 0)
# Panel TABLEUP (TableUp.exe --panel) przez UI Automation: dump | click <Name> [Index] | hwnd
# Panel nie ma x:Name (budowany w kodzie), więc przyciski szukamy po nazwie (Content / ToolTip).
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]
$win = $null
foreach ($p in (Get-Process TableUp -ErrorAction SilentlyContinue)) {
  $c = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)
  foreach ($x in $AE::RootElement.FindAll('Children', $c)) { if ($x.Current.BoundingRectangle.Width -lt 700) { $win = $x } }
}
if (-not $win) { "NO PANEL"; exit 1 }
switch ($Action) {
  "hwnd" { $win.Current.NativeWindowHandle }
  "dump" {
    foreach ($e in $win.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)) {
      $c = $e.Current
      if ($c.Name -or $c.HelpText) { "{0} | {1} | {2}" -f $c.ControlType.ProgrammaticName.Replace("ControlType.", ""), $c.Name, $c.HelpText }
    }
  }
  "click" {
    $all = @($win.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
      $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and ($_.Current.Name -like "*$Name*" -or $_.Current.HelpText -like "*$Name*") })
    if ($all.Count -le $Index) { "NOT FOUND: $Name (found $($all.Count))"; exit 1 }
    $all[$Index].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    "clicked $Name [$Index] of $($all.Count)"
  }
}
