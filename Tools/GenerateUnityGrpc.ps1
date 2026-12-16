$ErrorActionPreference = "Stop"
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$HOME/.nuget/packages" }
$tools = "$packages/grpc.tools/2.64.0"
$bin = "$tools/tools/windows_x64"
$out = "$PSScriptRoot/../Assets/Frameworks/Scripts/Generated"
New-Item -ItemType Directory -Force $out | Out-Null
foreach ($service in "Chat", "Friends", "Groups", "Matchmaking", "Players") {
    $proto = Get-Item "$PSScriptRoot/../Backend/GrcpAPI/$service/Dtos/$($service.ToLowerInvariant()).proto"
    & "$bin/protoc.exe" "-I$($proto.DirectoryName)" "-I$tools/build/native/include" "--csharp_out=$out" "--grpc_out=$out" "--grpc_opt=no_server" "--plugin=protoc-gen-grpc=$bin/grpc_csharp_plugin.exe" $proto.FullName
    if ($LASTEXITCODE) { throw "Failed to generate $service" }
}
