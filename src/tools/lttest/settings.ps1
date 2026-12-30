param([string]$Scale = "", [string]$Command = "", [switch]$Cancel)
# Okno ustawień (⚙) dużego okna TableUp: otwiera, zmienia skalę / komendę, "Zapisz" (albo "Anuluj").
# Klik ⚙ w osobnym wątku (Invoke przycisku z oknem modalnym potrafi czekać, aż okno się zamknie).
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]
function Tops { foreach ($p in (Get-Process TableUp -ErrorAction SilentlyContinue)) { $AE::RootElement.FindAll('Children', (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id))) } }
$main = Tops | Where-Object { $_.Current.Name -like '*połączenia*' } | Select-Object -First 1
if (-not $main) { "NO MAIN"; exit 1 }
$before = $main.Current.BoundingRectangle
$btn = $main.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'SettingsBtn')))
$btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()   # WPF: klik asynchroniczny, nie czeka na okno modalne
$dlg = $null
for ($i = 0; $i -lt 20 -and -not $dlg; $i++) {
  Start-Sleep -Milliseconds 300
  $dlg = $main.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'TABLEUP — ustawienia')))
  if (-not $dlg) { $dlg = Tops | Where-Object { $_.Current.Name -eq 'TABLEUP — ustawienia' } | Select-Object -First 1 }
}
if (-not $dlg) { "NO SETTINGS WINDOW"; exit 1 }
"okno ustawień otwarte"
function Find($ct, $name) { $dlg.FindAll('Descendants', (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $ct))) | Where-Object { $name -eq "" -or $_.Current.Name -eq $name } | Select-Object -First 1 }
if ($Scale) {
  $cb = Find ([System.Windows.Automation.ControlType]::ComboBox) ""
  $cb.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep -Milliseconds 400
  $item = $cb.FindAll('Descendants', (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | Where-Object { $_.Current.Name -eq "$Scale %" } | Select-Object -First 1
  $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
  $cb.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
  "skala -> $Scale %"
}
if ($Command) {
  $tb = Find ([System.Windows.Automation.ControlType]::Edit) ""
  $tb.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Command); Start-Sleep -Milliseconds 300
  $hint = $dlg.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like '*komenda*' -or $_.Current.Name -like '*AutoCAD (pgp)*' } | ForEach-Object { $_.Current.Name }
  "komenda -> $Command; podpowiedź: " + ($hint -join " | ")
}
$b = Find ([System.Windows.Automation.ControlType]::Button) $(if ($Cancel) { "Anuluj" } else { "Zapisz" })
$b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep 1
$after = $main.Current.BoundingRectangle
"okno przed: $before"
"okno po:    $after"
($main.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like '*Zapisano ustawienia*' } | ForEach-Object { "komunikat: " + $_.Current.Name })
