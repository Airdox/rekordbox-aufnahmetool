#requires -Version 7.0
param([string] $TestSource)

if (([System.Management.Automation.PSTypeName]'DjStudio.Core.Session.RecordingSession').Type) { return }

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName WindowsBase

$references = @(Get-ChildItem -LiteralPath (Join-Path $PSHOME 'ref') -Filter '*.dll' |
    Where-Object BaseName -ne 'WindowsBase' | Select-Object -ExpandProperty FullName)
$references += [System.Windows.Automation.AutomationElement].Assembly.Location
$references += [System.Windows.Automation.AutomationProperty].Assembly.Location
$references += [System.Windows.Rect].Assembly.Location
$sources = @(Get-ChildItem -Path $PSScriptRoot -Filter *.cs -Recurse |
    Where-Object { $_.DirectoryName -notmatch 'Launcher' } | Select-Object -ExpandProperty FullName)
if ($TestSource) { $sources += $TestSource }
Add-Type -Path $sources -ReferencedAssemblies $references
