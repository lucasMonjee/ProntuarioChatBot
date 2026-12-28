# WhatsApp e IA no servidor

Sobe, junto com o sistema, a **Evolution API** (conexão com o WhatsApp) e o **Ollama** (IA local). Tudo é opcional: sem o
passo 2, o `docker-compose.yml` funciona como antes.

```
seu celular ─► WhatsApp ─► número do assistente ─► evolution ─► api ─► ollama
                                                       ▲                 │
                                                       └──── resposta ───┘
```

## Antes de começar

- Servidor Linux com Docker e o plugin Compose, e acesso por SSH.
- Um **segundo número de WhatsApp** para o assistente. Mensagens do próprio número conectado são ignoradas.
- Memória: o `llama3.1` pede cerca de 8 GB livres. Com menos, use um modelo menor em `OLLAMA_MODEL`
  (`qwen2.5:1.5b` usa cerca de 1,2 GB, mas erra bastante e só serve para teste).

> A Evolution usa uma conexão **não oficial**: o WhatsApp pode bloquear o número. Não use um número importante.
> As mensagens passam pela Meta. A Evolution não as guarda, mas o sistema guarda as conversas com o assistente. Comece só com
> dados fictícios.

## Passo a passo

**1. No servidor, atualize o projeto** (ou clone, na primeira vez) e entre na pasta dele.

**2. Preencha o `.env`** (na primeira vez, `cp .env.example .env`). Além dos campos já existentes:

```bash
COMPOSE_FILE=docker-compose.yml:docker-compose.whatsapp.yml
EVOLUTION_API_KEY=      # openssl rand -hex 32
EVOLUTION_DB_PASSWORD=  # openssl rand -hex 32
EVOLUTION_INSTANCE=prontuario
OLLAMA_MODEL=llama3.1
COMPOSE_PROFILES=ollama # só se o Ollama for rodar neste servidor
```

Para usar o Ollama do **seu computador**, troque a última linha por `OLLAMA_BASE_URL=http://host.docker.internal:11434`
e siga "Ollama no seu computador", abaixo.

O `WEBHOOK_SECRET` também precisa ter ao menos 16 caracteres, só letras, números, `_` ou `-`.

**3. Suba tudo:**

```bash
docker compose up -d --build
```

**4. Baixe o modelo e crie a instância do WhatsApp:**

```bash
bash deploy/whatsapp-setup.sh
```

**5. Leia o QR Code.** O painel da Evolution só abre por túnel. No **seu computador**, deixe este comando aberto:

```bash
ssh -L 8081:127.0.0.1:8081 usuario@servidor
```

Abra `http://localhost:8081/manager`, entre com o endereço `http://localhost:8081` e a `EVOLUTION_API_KEY`, abra a instância
e gere o QR Code. No celular do **número do assistente**: WhatsApp > Aparelhos conectados > Conectar um aparelho.

**6. Autorize o seu número** no sistema, em **WhatsApp**: cadastre, escolha o usuário responsável e marque **Número ativo**. Para
retirar o acesso depois, use **Desativar** ou **Remover** na mesma tela. Se preencheu `SEED_PHONE`, apague-o do `.env` e rode
`docker compose up -d`; senão um número removido volta ativo ao reiniciar.

**7. Teste:** do seu celular, mande "oi" para o número do assistente.

## Ollama no seu computador

O computador abre um túnel SSH e o servidor usa o Ollama por ele; nada fica aberto na internet. A IA só responde com o
computador ligado, o Ollama aberto e o túnel conectado.

1. No **seu computador**, crie uma chave só para o túnel (sem passphrase):
   `ssh-keygen -t ed25519 -f "$env:USERPROFILE\.ssh\contabo_tunel" -C "tunel-ollama"`
2. No **servidor**, como root, com o conteúdo do arquivo `.pub`:
   `bash deploy/tunel-ollama-servidor.sh "ssh-ed25519 AAAA... tunel-ollama"`
3. No **seu computador**, deixe aberto: `.\scripts\tunel-ollama.ps1 -Servidor IP_DO_SERVIDOR`

## Se não responder

`docker compose logs --tail 50 api` mostra o motivo:

| No log da Api | O que fazer |
|---|---|
| Nada aparece | O número não está conectado (passo 5) ou o webhook não foi criado (repita o passo 4) |
| `Webhook:Secret não configurado` | Preencha `WEBHOOK_SECRET`, rode `docker compose up -d` e repita o passo 4 |
| `NotAuthorized` | Número não cadastrado ou inativo (passo 6) |
| `UserNotAllowed` | O usuário responsável está inativo ou sem permissão para usar a IA |
| `IgnoredFromSelf` | A mensagem saiu do próprio número do assistente; use outro celular |
| `Falha ao processar mensagem` | Problema no Ollama: `docker compose logs ollama` e confira o modelo. Com o Ollama no seu computador, veja se o túnel está aberto |
| `Falha ao responder na sessão` | Problema no envio: `docker compose logs evolution` |

O que for salvo em **Configurações > Ollama** ou **Evolution** vale mais que o `.env`. Se já salvou algo ali, use
`http://ollama:11434` e `http://evolution:8080` como endereços. Se trocar o `WEBHOOK_SECRET`, repita os passos 3 e 4.
Nunca abra a porta 8081 para a internet.
