<#
.SYNOPSIS
    Ambiente local de desenvolvimento sem Docker: PostgreSQL 16 portátil + segredos do usuário.

.DESCRIPTION
    setup   Baixa o PostgreSQL 16 portátil (binários oficiais da EDB, só na primeira vez), cria o banco em
            %LOCALAPPDATA%\ProntuarioChatBot, grava a string de conexão e a conta administradora de teste nos
            "user secrets" do .NET (fora do repositório) e inicia o banco.
    start   Inicia o PostgreSQL local.
    stop    Para o PostgreSQL local.
    status  Mostra se o banco está rodando.
    reset   Para o banco e APAGA os dados locais (pede confirmação). Rode "setup" de novo depois.

    Não precisa de administrador nem de Docker. Nada aqui é usado em produção.

.EXAMPLE
    .\scripts\dev-local.ps1 setup
    dotnet run --project ProntuarioChatBot.Web --launch-profile PostgreSQL
#>
param(
    [ValidateSet('setup', 'start', 'stop', 'status', 'reset')]
    [string]$Command = 'start',
    [int]$Port = 5433,
    [string]$PostgresVersion = '16.16'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # Invoke-WebRequest fica muito lento com a barra de progresso no PS 5.1

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Root     = Join-Path $env:LOCALAPPDATA 'ProntuarioChatBot'
$PgHome   = Join-Path $Root 'pgsql'
$PgBin    = Join-Path $PgHome 'bin'
$PgData   = Join-Path $Root 'pgdata'
$PgLog    = Join-Path $Root 'postgres.log'
$Database = 'prontuario_chatbot'
$Projects = @('ProntuarioChatBot.Web', 'ProntuarioChatBot.Api') # compartilham o mesmo UserSecretsId

function Invoke-Pg([string]$Exe, [string[]]$Arguments) {
    & (Join-Path $PgBin "$Exe.exe") @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Exe falhou (código $LASTEXITCODE)." }
}

function Test-PgRunning {
    & (Join-Path $PgBin 'pg_ctl.exe') status -D $PgData *> $null
    return $LASTEXITCODE -eq 0
}

function New-RandomSecret([int]$Length = 24) {
    $chars = 'abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789'.ToCharArray()
    $bytes = New-Object byte[] $Length
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    -join ($bytes | ForEach-Object { $chars[$_ % $chars.Length] })
}

function Install-Postgres {
    if (Test-Path (Join-Path $PgBin 'pg_ctl.exe')) { return }
    New-Item -ItemType Directory -Force $Root | Out-Null
    $url = "https://get.enterprisedb.com/postgresql/postgresql-$PostgresVersion-1-windows-x64-binaries.zip"
    $zip = Join-Path $Root "postgresql-$PostgresVersion.zip"
    Write-Host "Baixando PostgreSQL $PostgresVersion portátil (~360 MB, só na primeira vez)..."
    Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing
    Write-Host 'Extraindo...'
    $tmp = Join-Path $Root 'extract'
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
    Expand-Archive -Path $zip -DestinationPath $tmp
    Move-Item (Join-Path $tmp 'pgsql') $PgHome
    Remove-Item -Recurse -Force $tmp, $zip
}

function Start-Pg {
    if (-not (Test-Path $PgData)) { throw "Banco local não criado. Rode: .\scripts\dev-local.ps1 setup" }
    if (Test-PgRunning) { Write-Host "PostgreSQL local já está rodando (porta $Port)."; return }
    # Processo separado: se o servidor herdasse o console/saída deste script, o terminal ficaria preso até ele parar.
    $p = Start-Process -FilePath (Join-Path $PgBin 'pg_ctl.exe') -WindowStyle Hidden -PassThru -ArgumentList @(
        'start', '-D', "`"$PgData`"", '-l', "`"$PgLog`"", '-w', '-o', "`"-p $Port -c listen_addresses=localhost`"")
    $p.WaitForExit()
    if (-not (Test-PgRunning)) { throw "PostgreSQL não iniciou. Veja o log: $PgLog" }
    Write-Host "PostgreSQL local rodando em localhost:$Port."
}

function Set-Secret([string]$Key, [string]$Value) {
    # Os dois projetos usam o mesmo UserSecretsId: basta gravar uma vez.
    dotnet user-secrets set $Key $Value --project (Join-Path $RepoRoot $Projects[0]) | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Falha ao gravar o segredo $Key." }
}

function Invoke-Setup {
    Install-Postgres

    if (-not (Test-Path $PgData)) {
        $dbPassword = New-RandomSecret
        $pwFile = Join-Path $Root 'pw.tmp'
        Set-Content -Path $pwFile -Value $dbPassword -NoNewline -Encoding ascii
        try {
            # ICU: ILIKE/lower() tratam acentos como no PostgreSQL do Docker (o locale do Windows usaria WIN1252).
            Invoke-Pg 'initdb' @('-D', $PgData, '-U', 'postgres', "--pwfile=$pwFile", '-A', 'scram-sha-256',
                '-E', 'UTF8', '--locale-provider=icu', '--icu-locale=pt-BR', '--locale=C')
        }
        finally { Remove-Item -Force $pwFile }
        Set-Secret 'ConnectionStrings:Default' "Host=localhost;Port=$Port;Database=$Database;Username=postgres;Password=$dbPassword"
        Set-Secret 'Database:MigrateOnStartup' 'true'
    }

    Start-Pg

    $env:PGPASSWORD = ((dotnet user-secrets list --project (Join-Path $RepoRoot $Projects[0])) |
        Select-String 'Password=([^;]+)').Matches[0].Groups[1].Value
    try {
        $exists = & (Join-Path $PgBin 'psql.exe') -h localhost -p $Port -U postgres -tAc "SELECT 1 FROM pg_database WHERE datname='$Database'"
        if ($exists -ne '1') { Invoke-Pg 'createdb' @('-h', 'localhost', '-p', $Port, '-U', 'postgres', $Database) }
    }
    finally { Remove-Item Env:\PGPASSWORD }

    $secrets = dotnet user-secrets list --project (Join-Path $RepoRoot $Projects[0])
    if (-not ($secrets -match '^Seed:ProfessionalEmail')) {
        $adminPassword = "Dev-$(New-RandomSecret 12)-7"
        Set-Secret 'Seed:ProfessionalName' 'Administradora Local'
        Set-Secret 'Seed:ProfessionalEmail' 'admin@local.test'
        Set-Secret 'Seed:ProfessionalPassword' $adminPassword
        Write-Host ''
        Write-Host 'Conta de teste criada no primeiro "dotnet run":' -ForegroundColor Green
        Write-Host '  e-mail: admin@local.test'
        Write-Host "  senha:  $adminPassword"
        Write-Host '  (guardada nos user secrets; para ver de novo: dotnet user-secrets list --project ProntuarioChatBot.Web)'
    }

    Write-Host ''
    Write-Host 'Pronto. Para abrir o sistema:' -ForegroundColor Green
    Write-Host '  dotnet run --project ProntuarioChatBot.Web --launch-profile PostgreSQL'
    Write-Host '  e acesse http://localhost:63793'
}

switch ($Command) {
    'setup'  { Invoke-Setup }
    'start'  { Start-Pg }
    'stop'   { if (Test-PgRunning) { Invoke-Pg 'pg_ctl' @('stop', '-D', $PgData, '-m', 'fast') } else { Write-Host 'Já estava parado.' } }
    'status' { if (Test-PgRunning) { Write-Host "Rodando em localhost:$Port." } else { Write-Host 'Parado.' } }
    'reset'  {
        $answer = Read-Host "Isto APAGA todos os dados locais em $PgData. Digite APAGAR para confirmar"
        if ($answer -ne 'APAGAR') { Write-Host 'Cancelado.'; return }
        if (Test-PgRunning) { Invoke-Pg 'pg_ctl' @('stop', '-D', $PgData, '-m', 'fast') }
        Remove-Item -Recurse -Force $PgData
        foreach ($key in 'ConnectionStrings:Default', 'Seed:ProfessionalPassword', 'Seed:ProfessionalEmail', 'Seed:ProfessionalName') {
            dotnet user-secrets remove $key --project (Join-Path $RepoRoot $Projects[0]) | Out-Null
        }
        Write-Host 'Dados locais apagados. Rode "setup" para recriar.'
    }
}
