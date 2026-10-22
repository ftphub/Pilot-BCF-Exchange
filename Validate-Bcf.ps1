[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$Path
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$resolvedPath = (Resolve-Path $Path).Path
$archive = [System.IO.Compression.ZipFile]::OpenRead($resolvedPath)
try {
    $entryNames = @($archive.Entries | ForEach-Object FullName)
    $errors = New-Object System.Collections.Generic.List[string]

    foreach ($required in @('bcf.version', 'project.bcfp')) {
        if ($entryNames -notcontains $required) {
            $errors.Add("Нет обязательного файла: $required")
        }
    }

    $markupEntries = @($archive.Entries | Where-Object { $_.FullName -match '^[^/]+/markup\.bcf$' })
    if ($markupEntries.Count -eq 0) {
        $errors.Add('Не найдено ни одного markup.bcf.')
    }

    $topics = 0
    $comments = 0
    $viewpoints = 0
    $components = 0

    foreach ($entry in $markupEntries) {
        $reader = New-Object IO.StreamReader($entry.Open())
        try {
            [xml]$xml = $reader.ReadToEnd()
            if ($xml.Markup.Topic) { $topics++ }
            $comments += @($xml.Markup.Comment).Count

            $vpName = [string]$xml.Markup.Viewpoints.Viewpoint
            if ($vpName) {
                $folder = $entry.FullName.Substring(0, $entry.FullName.LastIndexOf('/') + 1)
                $vpEntry = $archive.GetEntry($folder + $vpName)
                if (-not $vpEntry) {
                    $errors.Add("Не найден viewpoint для $($entry.FullName): $vpName")
                }
                else {
                    $viewpoints++
                    $vpReader = New-Object IO.StreamReader($vpEntry.Open())
                    try {
                        [xml]$vpXml = $vpReader.ReadToEnd()
                        $components += @($vpXml.VisualizationInfo.Components.Selection.Component).Count
                    }
                    finally { $vpReader.Dispose() }
                }
            }
        }
        catch {
            $errors.Add("Ошибка XML в $($entry.FullName): $($_.Exception.Message)")
        }
        finally { $reader.Dispose() }
    }

    Write-Host "Файл: $resolvedPath"
    Write-Host "Тем: $topics"
    Write-Host "Комментариев: $comments"
    Write-Host "Точек взгляда: $viewpoints"
    Write-Host "Привязок к элементам: $components"

    if ($errors.Count -gt 0) {
        Write-Host 'Ошибки:' -ForegroundColor Red
        $errors | ForEach-Object { Write-Host " - $_" -ForegroundColor Red }
        exit 1
    }

    Write-Host 'Структура BCF прошла базовую проверку.' -ForegroundColor Green
}
finally {
    $archive.Dispose()
}
