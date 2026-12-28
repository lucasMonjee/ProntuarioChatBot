# Proposta de Arquitetura — Sistema de Gestão para Terapias Integrativas

> Documento de planejamento (dezembro de 2026). **Ainda não há código novo.** Ele parte da especificação funcional v1.0,
> da ficha física de anamnese (2 páginas) e do código que **já existe** neste repositório.

---

## 1. Ponto de partida: o que já existe

O repositório não está vazio. Há um sistema de aproximadamente 17 mil linhas, organizado em Clean Architecture:

```
ProntuarioChatBot.Domain          entidades com comportamento, regras puras
ProntuarioChatBot.Application     casos de uso (services), DTOs, portas, agente de IA, portão do WhatsApp
ProntuarioChatBot.Infrastructure  EF Core/Npgsql, repositórios, Ollama, Evolution, SMTP, Data Protection
ProntuarioChatBot.Web             ASP.NET Core MVC (Razor) — interface da profissional
ProntuarioChatBot.Api             REST /api/v1 + webhook da Evolution
ProntuarioChatBot.Tests           integração (SQLite), unidade, testes de arquitetura
```

### 1.1 Aderência à especificação

| Requisito da especificação | Situação atual | Ação proposta |
|---|---|---|
| Login, logout, sessão, recuperação de senha, vários usuários | **Pronto** (cookie, lockout, SecurityStamp, reset por e-mail, perfis + permissões) | Reaproveitar |
| Controle de permissões | **Pronto** (`Permission` flags, `RequirePermission`) | Reaproveitar e ajustar as permissões |
| Cadastro de pacientes | **Parcial**: só nome, CPF, nascimento, telefone, e-mail, status | Ampliar com os campos da ficha |
| Anamnese conforme a ficha física | **Divergente**: hoje é um *construtor genérico de formulários* (EAV: Form/Category/Question/Answer) | **Decisão D1** — proposta: modelo tipado |
| Histórico de anamneses | Parcial (vários `AnamnesisFilling` por paciente, mas editáveis) | Imutabilidade após finalização + revisões |
| Termo de compromisso | **Inexistente** | Novo módulo |
| Paciente preenche a própria ficha | **Inexistente** (só usuários internos preenchem) | Novo: link seguro com token (D2) |
| Atendimentos | **Pronto** (`Appointment` com anotações e evolução) | Reaproveitar |
| Observações da profissional | **Pronto** (`RecordEntry`) | Adicionar vínculo opcional com anamnese e flag "visível para a IA" |
| IA: provedor desacoplado / OpenRouter | **Parcial**: acoplado ao Ollama (`IOllamaClient`) | Nova porta `ILlmClient` com adaptadores (D3) |
| Análise individual estruturada | Parcial (chat "Análise" em texto livre) | Novo `AIAnalysisService` com saída estruturada |
| Comparação / análise longitudinal | **Inexistente** | Novo |
| Rastreabilidade (modelo, prompt, tokens) | **Inexistente** | Nova entidade `AIAnalysis` |
| Embeddings / RAG / pgvector | **Inexistente** (base de conhecimento sem vetores) | Fase 5 |
| WhatsApp com allowlist | **Pronto e robusto** (webhook autenticado, normalização E.164, idempotência, rate limit, sessão por número, acesso por paciente negado por padrão, confirmação de operações sensíveis) | Reaproveitar |
| Auditoria | Parcial (`ActivityLog`, sem dados clínicos) | Ampliar (leituras sensíveis, revisões) |
| Nginx, HTTPS, domínio | Caddy + docker-compose (HTTPS automático), IP fixo | Manter Caddy (D7); apontar `monje.app.br` |
| CI/CD, backups | **Inexistentes** | Fase 7 |
| .NET | `net8.0` | **Atualizar para .NET 10 (LTS)**: o suporte do .NET 8 terminou em 10/11/2026 |

**Conclusão:** a fundação (fases 1, 2 e 6 da especificação) está em grande parte pronta e bem feita. O trabalho real
concentra-se em: **anamnese fiel à ficha**, **termo**, **preenchimento pelo paciente**, **camada de IA desacoplada com
análises rastreáveis**, **comparação/longitudinal**, **RAG** e **produção** (CI/CD, backup, domínio).

---

## 2. Arquitetura proposta

### 2.1 Camadas (mantidas)

```
            ┌─────────────────────────┐      ┌───────────────────────────┐
 Navegador ─►  Web (MVC + Razor)      │      │  Api (REST + webhook)     ◄── Evolution API
 (profissional│ /Patients /Anamnesis  │      │  /webhooks/evolution      │
  e paciente) │ /Ai /Settings /f/{tk} │      │  /api/v1                  │
            └───────────┬─────────────┘      └─────────────┬─────────────┘
                        └──────────────┬───────────────────┘
                              ┌────────▼────────┐
                              │  Application    │  services, DTOs, prompts, RAG, portas
                              └────────┬────────┘
                              ┌────────▼────────┐
                              │   Domain        │  entidades + regras (sem dependências)
                              └─────────────────┘
                              ┌─────────────────┐
                              │ Infrastructure  │  EF Core + pgvector, LLM adapters, Evolution, SMTP
                              └─────────────────┘
```

Regra de dependência inalterada: `Domain ← Application ← Infrastructure ← Web | Api` (já verificada por `ArchitectureTests`).

### 2.2 Novos componentes por camada

**Domain**
- `Anamnesis` (tipada) + enums: `YesNo`, `PregnancyStatus`, `ExerciseFrequency`, `AlcoholConsumption`, `HealthConditionType`, `AnamnesisStatus`, `AnamnesisSource`.
- Regras: `Normal` incompatível com outras condições; campos condicionais (cirurgia → qual/quando; tratamento → qual; medicamento → qual; fuma → quantos); idade calculada na data da ficha; transição de status (rascunho → enviada → finalizada); anamnese finalizada não é alterada sem revisão registrada.
- `ConsentTerm`, `ConsentAcceptance`, `AnamnesisInvite`, `AIAnalysis`, `AIAnalysisSource`, `TextChunk`.

**Application**
- `AnamnesisService` (reescrito), `AnamnesisInviteService` (link do paciente), `ConsentService`.
- `AnamnesisComparer`: comparação **determinística** campo a campo (sem IA). Base para a tela "Compare" e para alimentar a IA.
- `Ai/`
  - `ILlmClient`: porta neutra (chat completion, saída JSON, uso de tokens).
  - `IEmbeddingClient`: porta para embeddings.
  - `PromptCatalog`: prompts versionados (arquivos `Prompts/*.v{N}.md` embutidos; a versão vai para o banco).
  - `AnamnesisContextBuilder`: monta o contexto **minimizado e pseudonimizado** (ver §5.3).
  - `AIAnalysisService`: individual, comparação, longitudinal; persiste `AIAnalysis`.
  - `RagService` + `EmbeddingIndexer`: indexação e recuperação **sempre filtradas por paciente**.
  - `AnalysisQueue` (fila em memória + `BackgroundService`): chamadas ao LLM levam de 10 a 60 s; a tela acompanha o status.
- O agente atual (`AgentRunner`/`ToolExecutor`) passa a usar `ILlmClient` em vez de `IOllamaClient`.

**Infrastructure**
- `OpenAiCompatibleLlmClient`: atende OpenRouter **e** qualquer API compatível com OpenAI (inclusive o próprio Ollama, que expõe `/v1`).
- `OllamaLlmClient`: adapta o cliente existente (para a transição).
- Npgsql + `Pgvector.EntityFrameworkCore`; índice HNSW.
- Seleção do provedor por configuração (`Ai:Provider`, `Ai:Model`, `Ai:EmbeddingModel`), com segredo cifrado pelo mecanismo existente (`AppSetting` + Data Protection).

**Web**
- `AnamnesisController`: Create/Edit (rascunho), Details, History, Compare, Finalize.
- `PatientFormController` (público, rota `/f/{token}`): ficha do paciente + termo, sem login, *rate-limited*.
- `AiController`: Analysis, Comparison, Longitudinal, History (status de processamento).
- `Settings/AiProvider`, `Settings/ConsentTerms`.

---

## 3. Modelo de dados (PostgreSQL)

### 3.1 Diagrama de relacionamentos

```mermaid
erDiagram
    Users ||--o{ AuthorizedPhoneNumbers : "possui"
    Users ||--o{ UserPatientAccesses : "acesso da IA"
    Patients ||--o{ UserPatientAccesses : ""
    Patients ||--o{ Anamneses : "tem várias"
    Anamneses ||--o{ AnamnesisHealthConditions : "condições"
    Anamneses ||--o{ AnamnesisRevisions : "alterações pós-finalização"
    Patients ||--o{ AnamnesisInvites : "links enviados"
    AnamnesisInvites |o--o| Anamneses : "gera"
    ConsentTerms ||--o{ ConsentAcceptances : "versão aceita"
    Patients ||--o{ ConsentAcceptances : ""
    Anamneses ||--o| ConsentAcceptances : ""
    Patients ||--o{ Appointments : "atendimentos"
    Patients ||--o{ RecordEntries : "observações"
    Anamneses |o--o{ RecordEntries : "opcional"
    Patients ||--o{ AIAnalyses : ""
    AIAnalyses ||--o{ AIAnalysisSources : "usou"
    Anamneses ||--o{ AIAnalysisSources : ""
    Patients ||--o{ TextChunks : "embeddings (isolados)"
    Anamneses |o--o{ TextChunks : ""
    Users ||--o{ ActivityLogs : "auditoria"
```

### 3.2 Tabelas novas ou alteradas

**`Patients`** (alterada): dados **atuais** do paciente.
`Id uuid PK, FullName, Cpf? (único quando presente — já existe, mantido), BirthDate?, MaritalStatus?, ChildrenAndAbortions?,
Profession?, Religion?, Address?, Neighborhood?, City?, Phone?, MobilePhone?, Email?, Status, CreatedByUserId?, CreatedAt, UpdatedAt`.
Índices: `FullName` (trigram `pg_trgm` para busca parcial), `MobilePhone`, `Phone`.

**`Anamneses`** (nova; substitui `AnamnesisFillings/Answers`): **um registro independente por ficha**.

| Grupo | Colunas |
|---|---|
| Identificação | `Id`, `PatientId FK`, `FormNumber int` (único), `FilledAt timestamp` (data + hora da ficha), `Status` (Draft/Submitted/Finalized), `Source` (Profissional/LinkPaciente/TranscriçãoPapel), `FilledByUserId?`, `InviteId?` |
| **Retrato dos dados pessoais na data** | `SnapshotName`, `SnapshotBirthDate`, `AgeAtFilling`, `SnapshotMaritalStatus`, `SnapshotChildrenAndAbortions`, `SnapshotProfession`, `SnapshotReligion`, `SnapshotAddress`, `SnapshotNeighborhood`, `SnapshotCity`, `SnapshotPhone`, `SnapshotMobilePhone` |
| Saúde | `SurgeryPerformed YesNo?`, `SurgeryDescription?`, `SurgeryWhen?` (texto: "2019", "há 5 anos"), `Pregnancy PregnancyStatus?`, `InTreatment YesNo?`, `TreatmentDescription?`, `MedicationDescription?` |
| Terapias / hábitos | `PreviousTherapy YesNo?`, `PreviousTherapyDescription?`, `PhysicalActivity?`, `Smokes YesNo?`, `CigarettesPerDay int?`, `Alcohol?` |
| Família | `FatherName?`, `FatherAge int?`, `MotherName?`, `MotherAge int?`, `PaternalGrandparents?`, `MaternalGrandparents?` |
| Textos livres | `SignificantFamilyEvents`, `RelationshipWithParentsAndSiblings`, `ExcludedOrForgottenMembers`, `CurrentEmotionalState`, `TraumaticExperiences`, `MainComplaint` (todos `text`) |
| Controle | `CreatedAt`, `UpdatedAt`, `SubmittedAt?`, `FinalizedAt?`, `xmin` (concorrência otimista) |

Índices: `(PatientId, FilledAt DESC)`, `FormNumber UNIQUE`.

> **Por que o retrato dos dados pessoais?** A especificação exige "consultar as respostas originais de cada período".
> Estado civil, filhos, profissão e endereço **mudam com o tempo** e, numa abordagem sistêmica, essas mudanças são
> relevantes. `Patients` guarda o valor atual; `Anamneses` guarda o que foi declarado naquela ficha.

**`AnamnesisHealthConditions`**: `(AnamnesisId, Condition)` PK composta. `Condition` ∈ {Diabetes, Hipertensão,
Hipotensão, Normal, Cardíaco, MarcaPasso, Alergia, ProblemaAuditivo, MedicamentoContínuo}. A regra "Normal é exclusiva"
fica no domínio (e é validada também no backend, não só no JS).

**`AnamnesisRevisions`**: `Id, AnamnesisId, ChangedByUserId, ChangedAt, Reason, ChangesJson jsonb` (campo → valor
anterior/novo). Só é usada se uma ficha **finalizada** for corrigida (D4).

**`AnamnesisInvites`**: `Id, PatientId, TokenHash (SHA-256, único), CreatedByUserId, CreatedAt, ExpiresAt, OpenedAt?,
SubmittedAt?, RevokedAt?, AnamnesisId?`. O token aparece só no link; no banco fica apenas o hash (mesmo padrão de
`PasswordResetTokens`).

**`ConsentTerms`**: `Id, Version (único), Text, ContentSha256, PublishedAt, IsActive`. Versão 1 = texto da ficha física.

**`ConsentAcceptances`**: `Id, PatientId, AnamnesisId?, ConsentTermId, AcceptedAt, Channel (Link/Presencial/Papel),
IpAddress?, UserAgent?, SignatureType (Checkbox/Desenhada/PapelDigitalizado), SignatureFileRef?, RecordedByUserId?`.
Sem `UPDATE`/`DELETE` pela aplicação (somente inserção).

**`RecordEntries`** (= *PatientObservation*, alterada): adicionar `AnamnesisId?`, `AppointmentId?`, `VisibleToAi bool` (padrão `false`).

**`AIAnalyses`**: `Id, PatientId, Type (Individual/Comparison/Longitudinal), Status (Queued/Running/Completed/Failed),
Provider, ModelName, PromptKey, PromptVersion, RequestedByUserId, ContextSha256, ResultJson jsonb, ResultMarkdown,
TokensInput?, TokensOutput?, LatencyMs?, ErrorCode?, CreatedAt, CompletedAt?`.
Índice `(PatientId, CreatedAt DESC)`. Análises nunca são sobrescritas: gerar de novo cria outro registro.

**`AIAnalysisSources`**: `(AIAnalysisId, SourceType, SourceId)` PK + `Role` (Atual/Anterior/Observação/Trecho RAG). Responde
"quais fichas e observações esta análise usou?".

**`TextChunks`** (Fase 5): `Id, PatientId NOT NULL, SourceType, SourceId, AnamnesisId?, FieldKey, ChunkIndex, Content,
ContentSha256, EmbeddingModel, Embedding vector(N), CreatedAt`.
Índices: `(PatientId)`, HNSW `vector_cosine_ops` em `Embedding`. Opcional: **Row-Level Security** do PostgreSQL por `PatientId`.

**Tabelas mantidas sem mudança estrutural**: `Users`, `PasswordResetTokens`, `AuthorizedPhoneNumbers` (+ `Description`),
`ConversationSessions/Messages`, `ProcessedWebhookMessages`, `UserPatientAccesses`, `PendingConfirmations`, `Appointments`,
`ActivityLogs`, `AiChats/Messages`, `KnowledgeDocuments`, `AppSettings`, `DataProtectionKeys`.

**Tabelas removidas (se D1 = modelo tipado)**: `AnamnesisForms`, `AnamnesisCategories`, `AnamnesisQuestions`,
`AnamnesisFillings`, `AnamnesisAnswers`.

### 3.3 Regras de integridade no banco
- `ON DELETE RESTRICT` em tudo que aponta para `Patients` e `Anamneses` (nada de cascata em dado clínico). Descarte por
  LGPD vira rotina explícita e auditada (§6).
- `CHECK` para coerência básica (ex.: `CigarettesPerDay >= 0`, `FatherAge BETWEEN 0 AND 130`).
- Datas em UTC (`timestamptz`); `FilledAt`/`ScheduledAt` em horário local, como já é feito em `Appointment`.

---

## 4. Fluxos principais

### 4.1 Anamnese preenchida pelo paciente
1. A profissional cadastra o paciente (ou apenas nome + celular) e clica em **Enviar ficha**.
2. Gera-se `AnamnesisInvite` (validade de 7 dias, configurável); o link `https://monje.app.br/f/{token}` é enviado por WhatsApp (Evolution) ou copiado.
3. O paciente abre o link → formulário em seções (mobile-first, campos condicionais) → lê e aceita o termo → envia.
4. Grava-se a `Anamnesis` com `Status=Submitted` + `ConsentAcceptance`; o convite é consumido (uso único).
5. A profissional revisa, completa e **finaliza**. A partir daí a ficha fica imutável (ou passa a ter revisões auditadas).

O paciente **não** tem login nem vê fichas anteriores. O link só grava; nunca lê dados existentes além do nome
(evita expor dados se o link vazar).

### 4.2 Análise da IA
```
Profissional clica "Analisar" ─► AIAnalysis(Queued) ─► fila ─► BackgroundService
   ├─ verifica permissão UseAI e acesso ao paciente
   ├─ AnamnesisContextBuilder: ficha atual (+ anteriores / diff determinístico / observações VisibleToAi)
   │     └─ pseudonimiza (nome → "Paciente", sem endereço, telefone ou CPF; idade em vez de data)
   ├─ [Fase 5] RagService: trechos do MESMO paciente quando o histórico excede o orçamento de tokens
   ├─ PromptCatalog: prompt versionado + JSON Schema de saída
   ├─ ILlmClient.CompleteAsync ─► valida o JSON ─► renderiza Markdown
   └─ grava AIAnalysis(Completed) + AIAnalysisSources + tokens ─► a tela atualiza
```

### 4.3 Saída estruturada (diferenciar relato de interpretação)
Cada item da resposta é um objeto com:
```json
{ "texto": "...", "tipo": "relato" | "interpretacao", "fontes": [{ "fichaId": "...", "campo": "MainComplaint" }] }
```
A tela mostra **relatos** (com a referência ao campo original, clicável) separados de **interpretações** (marcadas como
hipótese). Um item `relato` sem fonte é rejeitado na validação. Isso torna verificável a regra 5 da especificação.

### 4.4 Comparação
- **Camada 1, determinística (sem IA, sem custo):** diff campo a campo entre duas fichas (mudou / igual / novo / não
  respondido). Atende a tela *Compare* mesmo sem provedor de IA configurado.
- **Camada 2, IA:** recebe as duas fichas + o diff e responde às 7 perguntas da seção 9.2. O prompt instrui
  explicitamente: "ausência de menção ≠ melhora".

### 4.5 WhatsApp
Mantém o fluxo atual (`WebhookAuthenticator` → `IncomingMessageGate` → sessão → agente). Mudanças: o agente usa
`ILlmClient`; nova ferramenta `get_latest_analysis` (somente leitura); envio de convite de ficha pelo mesmo `IWhatsAppSender`.

---

## 5. Inteligência Artificial

### 5.1 Porta neutra
```csharp
public interface ILlmClient
{
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct);  // mensagens, ferramentas, JSON schema, temperatura
}
public sealed record LlmResponse(string Content, IReadOnlyList<LlmToolCall> ToolCalls,
                                 string Provider, string Model, int? InputTokens, int? OutputTokens);
public interface IEmbeddingClient
{
    Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct);
    string Model { get; } int Dimensions { get; }
}
```
Um adaptador **compatível com a API da OpenAI** cobre OpenRouter, Ollama (`/v1`) e a maioria dos provedores. Assim,
trocar de provedor é só configuração.

### 5.2 Prompts versionados
`Application/Ai/Prompts/analysis-individual.v1.md`, `analysis-comparison.v1.md`, `analysis-longitudinal.v1.md`,
`system-guardrails.v1.md`. Recursos embutidos, revisados em PR; o par `PromptKey`/`PromptVersion` fica gravado em cada análise.
O *guardrail* comum aplica as proibições da seção 9.4 e o contexto profissional (terapia sistêmica / constelação familiar,
sem diagnóstico).

### 5.3 Proteção dos dados enviados (LGPD)
- **Minimização:** só os campos necessários para aquele tipo de análise.
- **Pseudonimização:** o provedor nunca recebe nome, CPF, telefone, endereço ou data de nascimento. Nomes de familiares
  citados em texto livre continuam lá (não dá para removê-los com segurança): isso entra na análise de risco.
- Sem log do conteúdo enviado/recebido nos logs da aplicação (já é a política atual do código).
- Escolha do provedor (D3): processamento local (Ollama) ou externo com **retenção zero** e **sem uso para treinamento**,
  exigido por configuração da requisição.

### 5.4 RAG: escopo honesto
Para uma profissional autônoma, o histórico de **um** paciente (poucas fichas e observações) normalmente **cabe inteiro**
no contexto dos modelos atuais. Proposta:
1. **Padrão:** recuperação *estruturada* (ficha atual + anteriores + resumos de análises anteriores), sem embeddings.
2. **RAG semântico** apenas quando o contexto passar de um orçamento configurável de tokens (ex.: análise longitudinal com
   muitas fichas e observações) e para a busca na base de conhecimento.
3. `RagService.SearchAsync(Guid patientId, ...)`: o `patientId` é **parâmetro obrigatório** do repositório; não existe
   assinatura sem ele. Teste automatizado garante que nenhum resultado de outro paciente volte. RLS como segunda barreira.
4. Reindexação ao finalizar a ficha e ao criar observações `VisibleToAi`; apagar o paciente apaga os chunks.

---

## 6. Segurança e LGPD

| Tema | Proposta |
|---|---|
| Autenticação | Mantém o atual (hash do ASP.NET Identity, lockout, SecurityStamp). Adicionar **2FA por TOTP** para administradores (opcional, D8) |
| Autorização | Permissões por perfil (atual) + acesso por paciente para a IA (atual). Novas permissões: `RunAiAnalysis`, `FinalizeAnamnesis`, `ManageConsentTerms` |
| Link do paciente | Token de 256 bits; hash no banco; uso único; expiração; rate limit; `noindex`; sem leitura de dados |
| Transporte | HTTPS obrigatório (Caddy/Let's Encrypt), HSTS |
| Segredos | user-secrets/env + cifragem no banco (atual). Nunca no repositório |
| Banco | Não exposto à internet (atual). Disco da VPS cifrado, se o provedor permitir |
| Backups | `pg_dump` diário **criptografado** (age/gpg), cópia fora da VPS, retenção de 30 dias + mensais; **teste de restauração** mensal |
| Auditoria | `ActivityLogs` + registro de **leitura** de ficha/análise (quem, quando, qual paciente, sem conteúdo clínico) |
| Retenção/descarte | Rotina administrativa de anonimização/exclusão por paciente, auditada, incluindo embeddings e análises |
| Logs | Sem dados clínicos (política atual mantida) |
| Base legal / termos | O termo da ficha é **ciência do tratamento**, não consentimento LGPD. Prever um **aviso de privacidade** separado, versionado como o termo. Validação jurídica fica **fora do escopo técnico** |

---

## 7. Infraestrutura e publicação

```
                    monje.app.br (DNS A → VPS)
                           │ 443
                     ┌─────▼─────┐
                     │   Caddy   │  TLS automático, HSTS, rate limit básico
                     └──┬─────┬──┘
         /webhooks,/api │     │ resto
                  ┌─────▼┐   ┌▼─────┐
                  │ api  │   │ web  │        (containers .NET 10)
                  └──┬───┘   └──┬───┘
                     └────┬─────┘
                   ┌──────▼───────┐   ┌──────────────┐   ┌───────────────┐
                   │ postgres 17  │   │ Evolution API│   │ Ollama (opc.) │
                   │ + pgvector   │   │ (rede interna)│  │ embeddings    │
                   └──────────────┘   └──────────────┘   └───────────────┘
```

**CI/CD (GitHub Actions):**
1. `push`/PR → `dotnet build` + `dotnet test` (testes de integração com **PostgreSQL real via Testcontainers**, porque
   pgvector/jsonb não existem no SQLite usado hoje).
2. `main` → build das imagens → GHCR (tag = SHA do commit).
3. Deploy por SSH: `docker compose pull` → **migration bundle** (`efbundle`) executado como passo único e controlado →
   `docker compose up -d` → health check → rollback para a tag anterior em caso de falha.
4. Desativar `MigrateOnStartup` em produção.

Firewall (ufw): somente 22 (por chave, sem senha), 80 e 443. Monitoramento básico: endpoint `/health`, uptime externo,
alerta de falha de backup.

---

## 8. Plano de implementação (incremental)

Cada fase termina com build e testes verdes e é entregue em um PR revisável.

| Fase | Entrega | Principais arquivos |
|---|---|---|
| **0. Base técnica** | .NET 10; testes de integração em PostgreSQL (Testcontainers); GitHub Actions apenas com build + test | `*.csproj`, `global.json`, `ProntuarioChatBot.Tests/…`, `.github/workflows/ci.yml` |
| **1. Pacientes completos** | Novos campos da ficha no cadastro; busca por nome/telefone/cidade (trigram); listagem com última anamnese e último atendimento | `Domain/Entities`, `PatientService`, `PatientRepository`, `Views/Patients/*`, migration |
| **2. Anamnese tipada** | Entidade, regras, formulário em seções com condicionais (mobile-first), rascunho → finalizar, histórico, revisões, migração dos dados EAV (se houver) | `Domain/Anamnesis*`, `AnamnesisService`, `AnamnesisController`, `Views/Anamnesis/*`, `wwwroot/js/anamnesis.js` |
| **3. Termo + link do paciente** | `ConsentTerms` versionados; aceite; convite com token; formulário público; envio por WhatsApp | `ConsentService`, `AnamnesisInviteService`, `PatientFormController`, `Views/PatientForm/*` |
| **4. Comparação determinística** | Tela *Compare* (diff campo a campo) e linha do tempo do paciente | `AnamnesisComparer`, `Views/Anamnesis/Compare` |
| **5. Camada de IA** | `ILlmClient` + adaptadores; migração do agente; prompts v1; análise individual / comparação / longitudinal; `AIAnalyses` com rastreabilidade; fila em background; tela de histórico | `Application/Ai/*`, `Infrastructure/Ai/*`, `AiController`, `Views/Ai/*` |
| **6. RAG/pgvector** | Extensão pgvector, `TextChunks`, indexador, busca isolada por paciente + RLS, base de conhecimento vetorial | `RagService`, `EmbeddingIndexer`, migration |
| **7. Produção** | Domínio `monje.app.br`, Postgres 17 + pgvector, Evolution no compose, deploy automatizado, migration bundle, backups criptografados, firewall, monitoramento, teste de restauração | `docker-compose.yml`, `deploy/*`, `.github/workflows/deploy.yml` |

Ordem justificada: a IA (fase 5) depende de dados bem estruturados (fases 1–2); a comparação determinística (4) entrega
valor sem custo de IA e vira insumo para o prompt de comparação; o RAG (6) só se justifica depois de medir o tamanho real
dos contextos na fase 5.

---

## 9. Decisões

> **05/12/2026:** recomendações de D1 a D10 **aprovadas**. Ficam pendentes de confirmação: o provedor de LLM em
> produção (D3, depende de orçamento e parecer LGPD) e a existência de dados reais no banco atual (D9).

**Andamento:** Fase 0 implementada (.NET 10, testes em PostgreSQL via Testcontainers, CI no GitHub Actions).

| # | Decisão | Opções | Recomendação |
|---|---|---|---|
| **D1** | Modelo da anamnese | (a) **Tabela tipada** fiel à ficha; (b) manter o construtor genérico (EAV) e só cadastrar a ficha nele | **(a)**: validação forte, comparação simples, contexto de IA claro, é o que a especificação descreve. O custo é que mudar a ficha exige migration (evento raro) |
| **D2** | Como o paciente preenche | (a) **Link com token, sem conta**; (b) portal com login do paciente; (c) só a profissional preenche | **(a)** |
| **D3** | Provedor de LLM | (a) OpenRouter com retenção zero; (b) Ollama local na VPS (dados não saem, mas exige VPS com GPU ou muita RAM e entrega qualidade menor); (c) API direta de um provedor com contrato/DPA | Depende de orçamento e de parecer LGPD. Arquitetura suporta todas; sugiro começar com (a) + pseudonimização |
| **D4** | Edição de ficha finalizada | (a) Bloqueada; (b) **permitida com motivo + revisão auditada** | **(b)** |
| **D5** | WhatsApp para pacientes | (a) **Só a profissional usa a IA pelo WhatsApp**; pacientes recebem apenas links/avisos; (b) pacientes conversam com a IA | **(a)**. (b) aumenta muito o risco e não está detalhado na especificação |
| **D6** | Número da ficha | (a) **Sequencial automático**, editável na transcrição de fichas em papel; (b) sempre manual | **(a)** |
| **D7** | Proxy reverso | (a) **Manter Caddy** (já configurado, HTTPS automático); (b) trocar por Nginx + certbot | **(a)**: a especificação cita Nginx só como exemplo |
| **D8** | 2FA para a profissional | Sim / Não | Sim (TOTP), dado o tipo de dado tratado |
| **D9** | Dados existentes | Há dados reais no banco atual (fichas no construtor genérico)? | Se não houver, as tabelas EAV são simplesmente removidas; se houver, script de migração |
| **D10** | Assinatura do termo | (a) Aceite por checkbox com evidências (IP, data, versão); (b) + assinatura desenhada na tela; (c) + upload do papel assinado | (a) + (c) opcional |
