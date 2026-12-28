#!/usr/bin/env bash
# Baixa o modelo de IA (se o Ollama rodar neste servidor) e cria a instância do WhatsApp na Evolution API, já ligada à Api do sistema.
# Pode ser executado de novo: se a instância existir, só a configuração do webhook é refeita.
set -euo pipefail
cd "$(dirname "$0")/.."

EVOLUTION_URL="${EVOLUTION_URL:-http://127.0.0.1:8081}"
[ -f .env ] || { echo "Arquivo .env não encontrado. Copie o .env.example e preencha." >&2; exit 1; }

ler() { { grep -E "^$1=" .env || true; } | tail -n1 | cut -d= -f2- | tr -d "\r\"'"; }
exigir() {
  [[ "$2" =~ ^[A-Za-z0-9_-]{16,}$ ]] || {
    echo "$1 precisa ter ao menos 16 caracteres, só letras, números, _ ou -. Gere com: openssl rand -hex 32" >&2; exit 1; }
}

CHAVE=$(ler EVOLUTION_API_KEY); exigir EVOLUTION_API_KEY "$CHAVE"
SEGREDO=$(ler WEBHOOK_SECRET); exigir WEBHOOK_SECRET "$SEGREDO"
exigir EVOLUTION_DB_PASSWORD "$(ler EVOLUTION_DB_PASSWORD)"
INSTANCIA=$(ler EVOLUTION_INSTANCE); INSTANCIA=${INSTANCIA:-prontuario}
[[ "$INSTANCIA" =~ ^[A-Za-z0-9_-]+$ ]] || { echo "EVOLUTION_INSTANCE: use só letras, números, _ ou -." >&2; exit 1; }
MODELO=$(ler OLLAMA_MODEL); MODELO=${MODELO:-llama3.1}

# A chave vai por stdin (-K -) para não aparecer na lista de processos.
evo() { # método caminho [json]
  printf 'header = "apikey: %s"\n' "$CHAVE" |
    curl -sS -K - -o "$RESPOSTA" -w '%{http_code}' -X "$1" -H 'Content-Type: application/json' \
      ${3:+--data-binary "@$3"} "$EVOLUTION_URL$2"
}
RESPOSTA=$(mktemp); CORPO=$(mktemp); trap 'rm -f "$RESPOSTA" "$CORPO"' EXIT

if [ "${PULAR_MODELO:-}" != 1 ] && [[ ",$(ler COMPOSE_PROFILES)," == *,ollama,* ]]; then
  echo "Baixando o modelo de IA ($MODELO)..."
  docker compose exec -T ollama ollama pull "$MODELO"
fi

echo "Esperando a Evolution API..."
for i in $(seq 60); do
  codigo=$(evo GET "/instance/fetchInstances" 2>/dev/null || true)
  case "$codigo" in
    200) break ;;
    401) echo "A Evolution recusou a EVOLUTION_API_KEY do .env. Rode: docker compose up -d" >&2; exit 1 ;;
  esac
  [ "$i" = 60 ] && { echo "A Evolution não respondeu. Veja: docker compose logs evolution" >&2; exit 1; }
  sleep 2
done

WEBHOOK=$(printf '{"enabled":true,"url":"http://api:8080/webhooks/evolution","headers":{"apikey":"%s"},"byEvents":false,"base64":false,"events":["MESSAGES_UPSERT"]}' "$SEGREDO")

if [ "$(evo GET "/instance/connectionState/$INSTANCIA")" = 200 ]; then
  echo "A instância $INSTANCIA já existe; atualizando o webhook."
  printf '{"webhook":%s}' "$WEBHOOK" > "$CORPO"
  codigo=$(evo POST "/webhook/set/$INSTANCIA" "$CORPO")
else
  echo "Criando a instância $INSTANCIA."
  printf '{"instanceName":"%s","integration":"WHATSAPP-BAILEYS","qrcode":false,"groupsIgnore":true,"webhook":%s}' \
    "$INSTANCIA" "$WEBHOOK" > "$CORPO"
  codigo=$(evo POST "/instance/create" "$CORPO")
fi
case "$codigo" in
  200|201) ;;
  *) echo "A Evolution respondeu HTTP $codigo:" >&2; sed "s/$SEGREDO/***/g" "$RESPOSTA" >&2; echo >&2; exit 1 ;;
esac

echo "Pronto. Falta ler o QR Code: veja o passo 5 de docs/WHATSAPP.md."
