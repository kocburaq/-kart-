# Creates an EF Core migration using the .NET SDK inside Docker.
# (Windows Smart App Control blocks the locally built Isg.Api.dll, so `dotnet ef` cannot run on the host.)
#
# Usage:  .\new-migration.ps1 MigrationName
param([Parameter(Mandatory = $true)][string]$Name)

$backend = $PSScriptRoot
$script = @"
set -e
mkdir /work
cd /host && tar --exclude='*/bin' --exclude='*/obj' -cf - . | tar -xf - -C /work
cd /work
dotnet tool restore >/dev/null
dotnet restore src/Isg.Api >/dev/null
dotnet ef migrations add '$Name' -p src/Isg.Api -o Data/Migrations
cp src/Isg.Api/Data/Migrations/*.cs /host/src/Isg.Api/Data/Migrations/
"@

docker run --rm `
    -v "${backend}:/host" `
    -e "ConnectionStrings__Default=Host=localhost;Database=design;Username=x;Password=x" `
    mcr.microsoft.com/dotnet/sdk:10.0 `
    bash -c ($script -replace "`r", '')
if ($LASTEXITCODE -ne 0) { throw "Migration failed (exit code $LASTEXITCODE)." }
