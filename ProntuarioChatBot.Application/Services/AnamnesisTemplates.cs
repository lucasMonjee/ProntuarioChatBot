namespace ProntuarioChatBot.Application.Services;

/// <summary>Modelo inicial da ficha, transcrito da ficha em papel da clínica. Depois de criado, é editado pela tela.</summary>
public static class AnamnesisTemplates
{
    public const string IntegrativeTherapiesName = "Ficha de Anamnese - Terapias Integrativas";

    public static AnamnesisForm IntegrativeTherapies(DateTime now)
    {
        const QuestionType Text = QuestionType.ShortText, Long = QuestionType.LongText,
            One = QuestionType.SingleChoice, Many = QuestionType.MultipleChoice;

        var form = new AnamnesisForm { Name = IntegrativeTherapiesName, IsActive = true, CreatedAt = now, UpdatedAt = now };
        AnamnesisCategory section = null!;
        void Section(string name, string? description = null, bool staffOnly = false) =>
            form.Categories.Add(section = new AnamnesisCategory
                { Name = name, Description = description, StaffOnly = staffOnly, Order = form.Categories.Count + 1 });
        void Ask(string text, QuestionType type = Text, string? options = null, string? help = null) =>
            section.Questions.Add(new AnamnesisQuestion
                { Text = text, Type = type, Options = options?.Replace("; ", "\n"), HelpText = help, Order = section.Questions.Count + 1 });

        // Idade, número da ficha, data e hora não são perguntados: o sistema já tem.
        Section("Dados pessoais");
        Ask("Nome completo");
        Ask("Data de nascimento", QuestionType.Date);
        Ask("Estado civil");
        Ask("Profissão");
        Ask("Religião / espiritualidade");
        Ask("Endereço");
        Ask("Bairro");
        Ask("Cidade");
        Ask("Celular / WhatsApp");
        Ask("E-mail");
        Ask("Contato de emergência (nome)");
        Ask("Telefone do contato de emergência");
        Ask("Filhos (nomes e idades)");
        Ask("Gestações / perdas gestacionais", help: "Se quiser informar.");
        Ask("Como conheceu o atendimento?");

        Section("Saúde geral");
        Ask("Já fez alguma cirurgia?", QuestionType.YesNo);
        Ask("Qual cirurgia e quando?", help: "Se já fez.");
        Ask("Está grávida?", One, "Não; Sim; Não se aplica");
        Ask("De quantas semanas?", help: "Se estiver grávida.");
        Ask("Tratamento atual", Many, "Médico; Psicológico; Psiquiátrico; Nenhum");
        Ask("Qual tratamento e com qual profissional?", help: "Se fizer algum.");
        Ask("Tem ou já teve", Many, "Diabetes; Pressão alta; Pressão baixa; Problema cardíaco; Marca-passo; Epilepsia; " +
            "Problema auditivo; Problema de tireoide; Enxaqueca; Problema digestivo; Dor crônica");
        Ask("Outro problema de saúde");
        Ask("Alergias", help: "Látex, metal, esparadrapo, óleos ou outras.");
        Ask("Medicamentos de uso contínuo");

        Section("Hábitos");
        Ask("Sono", One, "Bom; Regular; Ruim");
        Ask("Horas de sono por noite");
        Ask("Exercício físico", One, "Nunca; Às vezes; Sempre");
        Ask("Qual exercício?");
        Ask("Fuma?", QuestionType.YesNo);
        Ask("Quantos cigarros por dia?", help: "Se fuma.");
        Ask("Bebida alcoólica", One, "Não; Socialmente; Com frequência");
        Ask("Alimentação e consumo de água");

        Section("Queixa principal");
        Ask("O que trouxe você até aqui?", Long);
        Ask("Desde quando?");
        Ask("Com que frequência?");
        Ask("O que estava acontecendo na sua vida quando começou?", Long);
        Ask("O que melhora?");
        Ask("O que piora?");
        Ask("Incômodo hoje", QuestionType.Scale, help: "De 0 (nenhum) a 10 (o maior possível).");

        Section("Corpo e emoções");
        Ask("Onde você sente no corpo?", Many, "Cabeça; Garganta; Peito; Estômago; Intestino; Costas; Ombros / pescoço; Pele; Articulações");
        Ask("Outro lugar do corpo");
        Ask("Emoções mais presentes", Many, "Ansiedade; Tristeza; Raiva; Medo; Culpa; Solidão; Irritação; Cansaço; Alegria; Calma");
        Ask("Outra emoção");
        Ask("Como você descreve seu estado emocional atual?", Long);
        Ask("Já passou por alguma experiência traumática?", Long, help: "Responda só se quiser.");

        Section("Histórico familiar", "Preencha só o que souber.");
        Ask("Sua família", QuestionType.Table, "Nome | Idade | Vivo(a)? | Saúde / causa da morte; Pai; Mãe; Avô paterno; Avó paterna; " +
            "Avô materno; Avó materna; Irmão(ã) 1; Irmão(ã) 2; Irmão(ã) 3; Companheiro(a)");
        Ask("Sua posição entre os irmãos");
        Ask("Quem criou você?");

        Section("Olhar sistêmico (constelação familiar)");
        Ask("Eventos significativos na família", Many, "Morte precoce; Doença grave; Separação; Aborto / perda gestacional; Adoção; " +
            "Falência / perda de bens; Migração; Vícios; Violência");
        Ask("Outro evento");
        Ask("Conte o que for importante (quem e quando)", Long);
        Ask("Como é a sua relação com seus pais e irmãos?", Long);
        Ask("Alguém da família foi excluído, esquecido ou é assunto proibido?", Long);
        Ask("Que situações se repetem na sua família?", Long);

        Section("Terapias e expectativas");
        Ask("Já fez alguma terapia integrativa?", Many, "Não; Auriculoterapia; Constelação familiar; Reiki; Florais; Acupuntura; Massagem");
        Ask("Outra terapia");
        Ask("Como foi a experiência?");
        Ask("O que você espera deste atendimento?", Long);

        Section("Avaliação da terapeuta", staffOnly: true);
        Ask("Observações da primeira sessão", Long);
        Ask("Tema a trabalhar e plano de atendimento", Long);
        Ask("Terapias indicadas");
        Ask("Nº de sessões previstas", QuestionType.Number);
        return form;
    }
}
