# Liga o Ollama deste computador ao servidor por um tunel SSH. Deixe a janela aberta; Ctrl+C encerra.
param(
    [Parameter(Mandatory)][string]$Servidor,
    [string]$Gateway = '172.17.0.1',
    [string]$Chave = "$env:USERPROFILE\.ssh\contabo_tunel"
)
if (-not (Test-Path $Chave)) { Write-Host "Chave nao encontrada: $Chave" -ForegroundColor Red; exit 1 }
while ($true) {
    try { Invoke-RestMethod 'http://127.0.0.1:11434/api/version' -TimeoutSec 5 | Out-Null }
    catch { Write-Host 'O Ollama nao esta respondendo neste computador. Abra o Ollama.' -ForegroundColor Yellow }
    Write-Host "$(Get-Date -Format HH:mm:ss) Conectando o tunel a $Servidor (Ctrl+C encerra)..."
    ssh -N -T -i $Chave -o IdentitiesOnly=yes -o BatchMode=yes -o ConnectTimeout=15 -o ExitOnForwardFailure=yes `
        -o ServerAliveInterval=20 -o ServerAliveCountMax=3 `
        -R "${Gateway}:11434:127.0.0.1:11434" "tunel@$Servidor"
    Write-Host "$(Get-Date -Format HH:mm:ss) Tunel desconectado; nova tentativa em 10 s." -ForegroundColor Yellow
    Start-Sleep 10
}
