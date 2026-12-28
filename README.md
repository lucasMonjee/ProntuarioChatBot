# ProntuarioChatBot

Sistema web de prontuário com assistente de IA, em **ASP.NET Core 8** (MVC + Razor, EF Core, PostgreSQL), integrado ao
**Ollama** (IA local) e à **Evolution API** (WhatsApp). A profissional opera tudo pelo navegador: não é preciso mexer
no banco de dados.

## Arquitetura (Clean Architecture + DDD)

```
src/
  ProntuarioChatBot.Domain          entidades com comportamento e regras puras (CPF, telefone, senha, permissões, anamnese)
  ProntuarioChatBot.Application     casos de uso (services), DTOs, agente de IA e ferramentas, portão do WhatsApp, sessões,
                                    autorização por paciente; define as PORTAS: repositórios, IUnitOfWork, IOllamaClient,
                                    IWhatsAppSender, IEmailSender, IPasswordHasher, IRuntimeSettings
  ProntuarioChatBot.Infrastructure  ADAPTADORES: EF Core/Npgsql (AppDbContext, migrações, repositórios), Ollama, Evolution,
                                    SMTP, Data Protection (segredos cifrados), cookie/políticas de permissão
  ProntuarioChatBot.Web             MVC (Controllers, Views Razor, ViewModels, wwwroot) – a interface da profissional
  ProntuarioChatBot.Api             REST /api/v1, webhook da Evolution, /api/admin e manutenção de sessões
tests/ProntuarioChatBot.Tests       integração (Web e Api sobre SQLite), unidade e testes de arquitetura
```

Regra de dependência: `Domain ← Application ← Infrastructure ← Web | Api`. O **Web** e o **Api** são hosts finos sobre as
mesmas camadas; o MVC chama a Application diretamente (não faz HTTP para a API). Controllers/endpoints não tocam o
`DbContext`: consultas ficam nos **repositórios**, regras nos **services** e nas **entidades**. `ArchitectureTests`
falha se alguém quebrar essa direção (ex.: Application referenciar EF Core, host usar `AppDbContext`).

## Módulos (seção 15)

| Módulo | Rota | Permissão | O que faz |
|---|---|---|---|
| Acesso | `/Account/*` | pública | login, esqueci/redefinir senha (e-mail), acesso negado, sessão expirada, perfil e troca de senha |
| Painel | `/` | `ViewPatients` | indicadores, próximas consultas, atividade recente, atalhos |
| Pacientes | `/Patients` | `ViewPatients` / `EditPatients` | tabela com busca, filtro de status, ordenação e paginação; detalhes, edição, histórico; acesso da IA por paciente (admin) |
| Anamnese | `/Anamnesis` | `ViewAnamnesis` / `EditAnamnesis` / `ConfigureForms` | formulários, categorias e perguntas configuráveis; preenchimento por seções; histórico e status (rascunho/concluída) |
| Consultas | `/Appointments` | `ManageAppointments` | paciente, data, descrição, anotações, evolução; histórico cronológico |
| Assistente de IA | `/Ai` | `UseAI` | escolha do paciente, contexto, análise, chat, histórico, fontes usadas, observações, confirmação antes de operações sensíveis |
| Funcionários | `/Users` | `ManageUsers` (só admin) | criar/editar, ativar/desativar, perfil e permissões |
| WhatsApp | `/WhatsApp` | `ManageWhatsApp` (só admin) | números autorizados, vínculo com usuário, ativar/desativar |
| Base de conhecimento | `/Knowledge` | `ManageKnowledgeBase` | documentos que a IA pode consultar |
| Configurações | `/Settings` | `ManageSettings` (só admin) | dados da profissional e da plataforma, Ollama (com teste de conexão e lista de modelos), Evolution, SMTP |

Perfis: **Administrator**, **Professional**, **Assistant**. As permissões administrativas (`ManageUsers`,
`ManageWhatsApp`, `ManageSettings`) só valem para o Administrator, mesmo que marcadas em outro perfil.

**Segredos** (chaves, senhas) nunca são exibidos: as telas mostram só "definido/não definido"; campo em branco
mantém o valor atual. No banco ficam cifrados (`enc:v1:`, Data Protection) e as chaves de cifragem ficam no próprio
banco.

## Dois modelos de acesso

- **Usuários da interface web**: acesso por *permissões* do perfil (tabela acima).
- **Agente de IA (web e WhatsApp)**: acesso por *paciente* (`UserPatientAccesses`), **negado por padrão**; quem cria
  o paciente recebe acesso, o administrador concede os demais em `Pacientes > Acesso`.

Autorização e confirmação são feitas **em código** (`ToolExecutor` / `IPatientAccessGuard`), nunca pelo modelo.
Operações sensíveis (gravar anotação/anamnese) só executam após confirmação: botão na web, `CONFIRMAR <código>` no
WhatsApp; ids e códigos são gerados pelo sistema.

## Fluxo de uma mensagem do WhatsApp (seção 14)

```
Evolution API ──POST /webhooks/evolution──► WebhookAuthenticator  (projeto Api)   (segredo no cabeçalho, tempo constante; 401 se inválido)
                                            IncomingMessageGate
                                              • só messages.upsert, conversa individual, ignora fromMe
                                              • número → E.164 (trata :dispositivo, @lid, 9º dígito BR)
                                              • número autorizado e ativo + usuário ativo + CanUseAgent
                                              • depois: idempotência e limite por minuto
                                            ConversationSessionService (sessão isolada por número)
                                            AgentRunner ──► Ollama /api/chat + ferramentas
```

Qualquer coisa fora do permitido devolve `200` vazio (não revela quem está autorizado), não grava nada e **não
chega ao Ollama**. O seed autoriza apenas o número da profissional.

Ferramentas do agente (`Agent/Tools`): `search_patients`, `get_patient`, `get_patient_records`,
`add_record_entry` (confirmação), `get_patient_appointments`, `get_patient_anamnesis`,
`save_patient_anamnesis` (confirmação), `search_knowledge_base`. A anamnese de exemplo é criada pelo seed; o
formulário real pode ser montado em `Anamnese > Formulários`.

## API REST (`/api/v1`, projeto Api)

Login em `POST /api/v1/auth/login` (`{ "email", "password" }`, cookie de sessão; mesmas regras de bloqueio das telas).
Mesmas permissões das telas. Escritas exigem o cabeçalho `RequestVerificationToken`
(valor de `GET /api/v1/csrf`). Erros de validação: `400` com `ProblemDetails`; sem login: `401`; sem permissão: `403`.

`dashboard` · `patients` (+ `/{id}/history`, `/{id}/status`) · `appointments` · `anamnesis` (forms, categories,
questions, fillings, `fillings/{id}/answers`) · `users` · `whatsapp-numbers` · `knowledge` ·
`settings/{ollama|evolution|smtp|professional|platform}` (segredos mascarados) · `ai/chats` (mensagens e confirmações).

O módulo antigo `/api/admin/*` (cabeçalho `X-Admin-Key`) continua disponível; fica bloqueado se `Admin:ApiKey` estiver vazia.

## Configuração

Segredos **não** vão no `appsettings.json`; use `dotnet user-secrets` ou variáveis de ambiente. Depois de subir, a
maior parte pode ser alterada em **Configurações** (valores do banco sobrepõem o `appsettings`).

| Chave | Função |
|---|---|
| `ConnectionStrings:Default` | PostgreSQL |
| `Database:MigrateOnStartup` | `true` aplica as migrações e o seed ao iniciar |
| `Seed:ProfessionalName/Email/Phone/Password` | administradora inicial e único número de WhatsApp autorizado |
| `Webhook:Secret`, `Webhook:InstanceName`, `Webhook:ConnectedNumber` | autenticação e filtros do webhook (segredo vazio = tudo rejeitado) |
| `Ollama:*` | `BaseUrl`, `Model` (precisa suportar *tools*, ex.: `llama3.1`), `Enabled`, `SystemPrompt` ... |
| `Evolution:BaseUrl`, `ApiKey`, `InstanceName` | envio das respostas |
| `Smtp:*` | e-mails de redefinição de senha |
| `Admin:ApiKey` | chave do módulo `/api/admin` |

Web e Api compartilham o mesmo banco: use a mesma `ConnectionStrings:Default` (e os mesmos `Seed:*`/`Ollama:*`...) nos dois
(user-secrets de cada projeto ou variáveis de ambiente). Só um deles precisa de `Database:MigrateOnStartup=true`.

```powershell
# Interface web (MVC)
dotnet user-secrets init --project src/ProntuarioChatBot.Web
dotnet user-secrets set "ConnectionStrings:Default" "<conexão PostgreSQL>" --project src/ProntuarioChatBot.Web
dotnet user-secrets set "Seed:ProfessionalEmail" "voce@exemplo.com" --project src/ProntuarioChatBot.Web
dotnet user-secrets set "Seed:ProfessionalPassword" "<senha-forte>" --project src/ProntuarioChatBot.Web
dotnet user-secrets set "Seed:ProfessionalPhone" "+55XXXXXXXXXXX" --project src/ProntuarioChatBot.Web
dotnet user-secrets set "Database:MigrateOnStartup" "true" --project src/ProntuarioChatBot.Web
dotnet run --project src/ProntuarioChatBot.Web

# API REST + webhook (para a Evolution API e integrações)
dotnet user-secrets init --project src/ProntuarioChatBot.Api
dotnet user-secrets set "ConnectionStrings:Default" "<conexão PostgreSQL>" --project src/ProntuarioChatBot.Api
dotnet user-secrets set "Webhook:Secret" "<segredo-forte>" --project src/ProntuarioChatBot.Api
dotnet run --project src/ProntuarioChatBot.Api
```

### Ver o sistema localmente (sem PostgreSQL)

```powershell
dotnet run --project src/ProntuarioChatBot.Web --launch-profile Local
```

Abra `http://localhost:63793`. O perfil `Local` usa um banco SQLite em arquivo (`src/ProntuarioChatBot.Web/prontuario-local.db`, fora do
Git) e cria a administradora de teste definida em `Properties/launchSettings.json`. Use só dados fictícios. Se as entidades mudarem, apague o arquivo
para recriá-lo. O SQLite é recusado fora de Development.

## Onde fica cada coisa

`Web/Controllers`, `Web/Views`, `Web/ViewModels`, `Web/TagHelpers`, `Web/wwwroot` · `Api/Rest` (REST), `Api/Webhook`,
`Api/Admin`, `Api/Auth` · `Application/Services` (regras de negócio), `Application/Agent` (Ollama, ferramentas, runner),
`Application/Webhook` e `Application/Sessions` (portão e sessões), `Application/Abstractions` (portas) ·
`Infrastructure/Persistence` (contexto, migrações, `Repositories/`) · `Infrastructure/Services` (configurações cifradas,
SMTP, hash de senha) · `Infrastructure/Agent` (clientes Ollama e Evolution) · `Infrastructure/Security` (cookie e
políticas) · `Domain/Entities` e `Domain/Rules`.

## Testes e migrações

```powershell
dotnet test
dotnet ef migrations add <Nome> --project src/ProntuarioChatBot.Infrastructure --startup-project src/ProntuarioChatBot.Web --output-dir Persistence/Migrations
```

Os testes usam SQLite em memória e simulam Ollama, Evolution e e-mail: cobrem autenticação, permissões, CSRF,
validações, cada módulo (telas MVC e REST), o portão do WhatsApp, o agente e as confirmações, uma varredura das telas e
os testes de arquitetura (direção das dependências entre camadas).

## Limites desta verificação

Foi testado com SQLite e serviços simulados. **Não foi exercitado** contra um PostgreSQL, Ollama ou Evolution reais:
a migração `InitialCreate` (em `Infrastructure/Persistence/Migrations`) foi gerada para Npgsql mas não aplicada a um servidor, e o comportamento do modelo com
as ferramentas depende do modelo escolhido. Não houve revisão visual em navegador nesta etapa.
