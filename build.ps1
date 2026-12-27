param([string]$Out)
# Buduje samodzielny plik dist\VntdWardrobe.exe (nie wymaga instalowania .NET).
dotnet publish "$PSScriptRoot\src\VntdWardrobe.csproj" -c Release -r win-x64 --self-contained `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:PublishReadyToRun=true -p:DebugType=none `
  -o $(if ($Out) { $Out } else { "$PSScriptRoot\dist" })
