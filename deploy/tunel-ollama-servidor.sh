#!/usr/bin/env bash
# Prepara o servidor para receber o túnel do Ollama que roda em outro computador.
# Uso (root): bash deploy/tunel-ollama-servidor.sh "ssh-ed25519 AAAA... comentario"
# O usuário criado não abre terminal nem lê arquivos: a chave só serve para publicar o Ollama na rede do Docker.
set -euo pipefail
[ "$(id -u)" = 0 ] || { echo "Execute como root." >&2; exit 1; }
CHAVE="${1:-}"
[[ "$CHAVE" =~ ^ssh-ed25519\ [A-Za-z0-9+/=]+(\ [A-Za-z0-9@._-]+)?$ ]] || { echo "Informe a chave pública ssh-ed25519 (arquivo .pub)." >&2; exit 1; }

USUARIO=tunel
PORTA=11434
GATEWAY=$(docker network inspect bridge -f '{{(index .IPAM.Config 0).Gateway}}')
[[ "$GATEWAY" =~ ^172\.|^10\.|^192\.168\. ]] || { echo "Endereço da rede do Docker inesperado: $GATEWAY" >&2; exit 1; }

id "$USUARIO" >/dev/null 2>&1 || useradd --system --create-home --shell /usr/sbin/nologin "$USUARIO"
CASA=$(getent passwd "$USUARIO" | cut -d: -f6)
install -d -m 700 -o "$USUARIO" -g "$USUARIO" "$CASA/.ssh"
printf 'restrict,port-forwarding,permitlisten="%s:%s" %s\n' "$GATEWAY" "$PORTA" "$CHAVE" > "$CASA/.ssh/authorized_keys"
chown "$USUARIO:$USUARIO" "$CASA/.ssh/authorized_keys"; chmod 600 "$CASA/.ssh/authorized_keys"

cat > /etc/ssh/sshd_config.d/10-tunel-ollama.conf <<C
Match User $USUARIO
    AllowTcpForwarding remote
    GatewayPorts clientspecified
    PermitListen $GATEWAY:$PORTA
    PermitTTY no
    ForceCommand /usr/sbin/nologin
    ClientAliveInterval 20
    ClientAliveCountMax 3
Match all
C
sshd -t || { rm -f /etc/ssh/sshd_config.d/10-tunel-ollama.conf; echo "Configuração do SSH recusada; nada foi aplicado." >&2; exit 1; }
systemctl reload ssh

# Só os contêineres (redes privadas do Docker) alcançam a porta; a internet continua bloqueada.
if command -v ufw >/dev/null; then ufw allow from 172.16.0.0/12 to "$GATEWAY" port "$PORTA" proto tcp >/dev/null; fi
echo "Servidor pronto. No computador: scripts/tunel-ollama.ps1 -Servidor IP -Gateway $GATEWAY"
