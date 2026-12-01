[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$CharacterId,
    [string[]]$ActionId = @()
)
$ErrorActionPreference = 'Stop'
foreach ($id in @($CharacterId) + $ActionId) {
    if ($id -cnotmatch '\A[a-z0-9][a-z0-9-]{0,63}\z' -or $id -match '\A(con|prn|aux|nul|com[1-9]|lpt[1-9])\z') {
        throw "角色和动作 ID 使用小写英文字母、数字或短横线：$id"
    }
}
$library = Join-Path (Split-Path $PSScriptRoot -Parent) 'Assets/Characters'
$role = Join-Path $library $CharacterId
$folders = @('Portraits/Standard','Portraits/Chibi','Animations','Sources/References','Sources/Prompts','Previews')
foreach ($action in $ActionId) { $folders += "Animations/$action","Sources/$action" }
foreach ($folder in $folders) {
    [void][IO.Directory]::CreateDirectory((Join-Path $role $folder))
}
Write-Output $role
