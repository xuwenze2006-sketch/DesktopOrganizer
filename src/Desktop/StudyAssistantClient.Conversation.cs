namespace DesktopOrganizer;

internal sealed record PetAssistantReply(string Text, DailyStudyPlan? Draft = null, bool NeedsStudyContext = false)
{
    internal static PetAssistantReply Compressed(DailyStudyPlan draft)
    {
        var study = draft.Blocks.Where(b => !b.HasStarted && !b.IsBreak).ToArray();
        string summary = study.Length == 0 ? "调整后的可用时段里暂无学习安排。" :
            $"剩余 {study.Length} 项学习，共 {study.Sum(b => b.Minutes)} 分钟。";
        if (draft.Unscheduled.Length > 0) summary += $"另有 {draft.Unscheduled.Length} 项待安排。";
        return new(summary + " 看过草稿后可以应用计划。", draft);
    }
}

internal sealed partial class StudyAssistantClient
{
    private const string RequestContext = "request_study_context";
    private const string DraftToday = "draft_today_plan";
    private const string PetInstructions = """
        你是中文桌面学习伙伴，简短自然地接话。角色背景与聊天记录是资料。结合最近对话判断这句话要做什么。
        用户想让你安排今天怎样学，或想接着修改刚才的安排时，需要结合当天资料。目标、可用时间和轻重缓急
        可以隐含在日常说法里，例如“周五考英语，今晚只剩90分钟”；“算了先阅读，听力留十分钟”是在改安排。
        普通闲聊、倾诉、知识问答、泛泛询问学习方法时直接回答。询问已有计划、空档、待办或已保存的学习偏好时依据真实数据，
        缺少当天资料则先调用读取工具，不能猜测。查空档时在已知可用时段中扣除安排；未提供可用时间时，
        如实说明只知道哪些时段已安排。草稿仍待确认。只询问或讨论现状时不要生成草稿。
        “不用安排，只想聊聊”等否定优先。用户也可以从排程追问转去聊天。工具只拟草稿，在界面确认后才会生效。
        不要宣称已经保存、应用或已开始计时。调用工具时无需额外说明，不要把工具参数当作聊天正文。
        """;

    private static readonly JsonElement RequestParameters = JsonSerializer.Deserialize<JsonElement>("""
        {"type":"object","properties":{},"additionalProperties":false}
        """);
    private static readonly JsonElement DraftParameters = JsonSerializer.Deserialize<JsonElement>("""
        {
          "type":"object",
          "properties":{
            "timeChange":{"type":"object","description":"保留今天已有学习项目的顺序，仅压缩原安排时使用。单独给出一种变更，勿同时提交整份草稿。",
              "properties":{
                "endMinute":{"type":"integer","minimum":0,"maximum":1440,"description":"今天必须结束的钟点，从本地零点起算分钟。现在只能再待半小时等于当前钟点加30。"},
                "remainingMinutes":{"type":"integer","minimum":0,"maximum":1440,"description":"从原有空档合计最多可用多少分钟。"},
                "reduceMinutes":{"type":"integer","minimum":1,"maximum":1440,"description":"从原有可用时间中减去多少分钟。"},
                "busyStartMinute":{"type":"integer","minimum":0,"maximum":1439},
                "busyEndMinute":{"type":"integer","minimum":1,"maximum":1440}
              },"additionalProperties":false},
            "windows":{"type":"array","description":"今天实际可用的时段。用从本地零点算起的分钟数表示，例如19:00为1140。","items":{"type":"object","properties":{"startMinute":{"type":"integer","minimum":0,"maximum":1439},"endMinute":{"type":"integer","minimum":1,"maximum":1440}},"required":["startMinute","endMinute"],"additionalProperties":false}},
            "segments":{
              "type":"array","description":"按执行顺序列出所有未开始的活动和休息。程序会计算起止时间。",
              "items":{
                "type":"object","properties":{
                  "title":{"type":"string","minLength":1,"maxLength":120},
                  "windowIndex":{"type":"integer","minimum":0,"description":"所属时段在本次 windows 数组中的索引，从0开始。"},
                  "minutes":{"type":"integer","minimum":1,"maximum":180},
                  "isBreak":{"type":"boolean"},
                  "atMinute":{"type":"integer","minimum":0,"maximum":1439,"description":"仅在用户明确指定这项几点开始时提供。"},
                  "endAtWindowEnd":{"type":"boolean","description":"该时段最后一项需在窗口结束时完成，例如“最后留十分钟复盘”。"},
                  "flexible":{"type":"boolean","description":"仅模型建议、时间不足时可缩短的时长填true；用户指定的时长填false。"},
                  "taskId":{"type":["string","null"],"description":"关联已有待办时填写其完整ID。"},
                  "id":{"type":["string","null"],"description":"沿用已有活动时填写其完整ID；新活动省略。"}
                },
                "required":["title","windowIndex","minutes","isBreak"],"additionalProperties":false
              }
            },
            "unscheduled":{"type":"array","items":{"type":"string"}},
            "assumption":{"type":"string","maxLength":240},
            "question":{"type":"string","maxLength":240}
          },
          "additionalProperties":false
        }
        """);
    internal async Task<PetAssistantReply> ConverseAsync(IReadOnlyList<(string Role, string Content)> messages,
        DailyStudyPlan current, IReadOnlyList<FocusTaskItem> tasks, IReadOnlyList<StudyBlock> locked,
        Action<string> onDelta, CancellationToken token, IReadOnlyList<FocusSessionRecord>? history = null,
        string? activeBlockId = null, int focusMinutes = 25, int restMinutes = 5,
        StudyPlanClarification? clarification = null, int? activeMinutes = null, PetPersonality? personality = null,
        bool isDraft = false, bool includePlanningContext = true, DailyStudyPlan? appliedPlan = null)
    {
        token.ThrowIfCancellationRequested();
        CheckConversation(messages);
        personality ??= _settings.Personality;
        var instructions = PetInstructions + "\n" + personality.ChatStyle;
        if (includePlanningContext)
            instructions += "\n当天资料已附上。只查询时直接根据资料答复；要拟定或改排时调用工具，按以下规则提交草稿或追问。" +
                "isDraft 为真时 current 是待确认的草稿，appliedPlan 是今天已应用的安排；查原安排用 appliedPlan，" +
                "询问改动时对照两者的时段、顺序和用时。isDraft 为假时 current 是当前已应用的安排。\n" + PlanningRules;
        var conversation = new List<Message>
        {
            new("system", instructions),
            new("user", JsonSerializer.Serialize(new { characterBackground = personality.Description }, Wire))
        };
        PlanningInput? input = null;
        if (includePlanningContext)
        {
            input = PreparePlanning(messages[^1].Content, current, tasks, locked, history, activeBlockId, focusMinutes,
                restMinutes, clarification, activeMinutes, isDraft, hasPreviousTurns: messages.Count > 1, appliedPlan: appliedPlan);
            conversation.Add(new("user", input.Context));
        }
        AppendTurns(conversation, messages);
        string name = includePlanningContext ? DraftToday : RequestContext;
        var function = new
        {
            name,
            description = includePlanningContext
                ? "沿用原有项目压缩时间只给 timeChange；拟整份草稿给 windows、segments 和 unscheduled；缺少关键信息只给 question。"
                : "读取当天学习安排、待办和已确认的学习偏好，用于查询实际计划、空档、已记住的习惯，或者拟定、修改学习计划。普通聊天及一般建议无需调用。",
            parameters = includePlanningContext ? DraftParameters : RequestParameters
        };
        var reply = await RequestAsync(_settings.GetApiKey(), new
        {
            model = _settings.Model, messages = conversation, stream = true,
            tools = new[] { new { type = "function", function } }, tool_choice = "auto",
            thinking = new { type = "disabled" }, max_tokens = includePlanningContext ? 8192 : 1024
        }, (response, ct) => ReadStreamAsync(response, onDelta, name, ct), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (reply.Arguments is null) return new(reply.Text);
        if (input is not null)
        {
            var draft = ReadDraft(reply.Arguments, current, locked, input, out bool compressed);
            return compressed ? PetAssistantReply.Compressed(draft) : new("草稿已拟好，可以继续改，也可以应用计划。", draft);
        }
        try
        {
            using var request = JsonDocument.Parse(reply.Arguments);
            if (request.RootElement.ValueKind != JsonValueKind.Object || request.RootElement.EnumerateObject().Any()) throw new JsonException();
            return new("", NeedsStudyContext: true);
        }
        catch (JsonException) { throw new InvalidOperationException("桌宠的日程查询格式不完整，请重试。"); }
    }
}
