using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

internal sealed class ChatOpeningDirection
{
    internal readonly string Id, Label, Guide, BackupQuestion;
    internal readonly int Depth;

    internal ChatOpeningDirection(string id, string label, int depth, string guide, string backupQuestion)
    { Id = id; Label = label; Depth = depth; Guide = guide; BackupQuestion = backupQuestion; }
}

// A topic direction specifies the reasoning or conversational task; the model still writes the wording.
internal static class ChatOpeningContent
{
    internal const int Light = 0, Balanced = 1, Deep = 2;

    private static readonly Dictionary<string, ChatOpeningDirection[]> Directions = new Dictionary<string, ChatOpeningDirection[]>
    {
        { "study", new[] {
            Direction("study-mechanism", "机制与关键变量", Deep, "从一个具体机制、因果关系或关键变量切入，请用户解释哪项影响更值得观察。", "聊聊{0}吧，如果只能先找一个影响结果的关键变量，你会从哪里入手？"),
            Direction("study-evidence", "证据与验证", Deep, "提出一个可验证的假设或判断，请用户考虑哪种观察、对照或证据能区分不同解释。", "关于{0}，如果要验证一种解释，你最想先看什么样的对照或证据？"),
            Direction("study-method", "方法取舍", Balanced, "围绕该领域的一种方法、工具或学习路径比较两种合理取舍，询问判断标准，避免假定用户已用过。", "对于{0}，你更关注方法的可靠性还是实际操作的便利，通常怎么权衡？"),
            Direction("study-application", "应用与边界", Deep, "给出一个明确的应用条件或假设变化，邀请用户探讨概念何时适用、何时可能失效。", "要把{0}里的思路应用到一个不同的条件，你觉得最需要先检查什么限制？"),
            Direction("study-learning", "概念与小经验", Light, "挑一个具体概念、常见困难或实用技巧，邀请用户交流例子或学习经验。", "在{0}里，有没有一个你觉得用具体例子讲会特别容易理解的概念？")
        } },
        { "interests", new[] {
            Direction("interest-detail", "细节与观察", Light, "围绕作品、活动或兴趣中一个可感知的细节发问，例如构图、音色、节奏、自然现象或观察方法。", "聊聊{0}，你最容易被哪种细节吸引，为什么会注意到它？"),
            Direction("interest-contrast", "风格与取舍", Balanced, "选两个具体可比较的风格、做法或体验，请用户说说更偏好哪一种和判断依据。", "在{0}里，你更喜欢精心设计的效果还是自然偶然的效果，为什么？"),
            Direction("interest-experiment", "创作与实践", Balanced, "设计一个低门槛的创作、观察或探索小尝试，邀请用户分享选择或设想。", "如果给{0}安排一个小小的探索任务，你最想尝试改变哪个细节？"),
            Direction("interest-meaning", "表达与感受", Deep, "从作品表达、氛围、审美判断或兴趣的意义切入，提出一个有具体参照的开放问题。", "你觉得{0}最能打动人的地方，是表现方式还是它带来的联想和感受？"),
            Direction("interest-recommend", "推荐与经验", Light, "问一个有明确条件的推荐或经验，例如入门、特定氛围、特定目标，避免泛泛索要推荐。", "如果向刚接触{0}的人推荐一个入门体验，你会怎么选？")
        } },
        { "life", new[] {
            Direction("life-observe", "日常观察", Light, "从不涉及隐私的具体日常细节切入，请用户分享一个简单的观察或选择。", "关于{0}，你有没有一个觉得很容易被忽略、却能改善体验的小细节？"),
            Direction("life-tradeoff", "实际取舍", Balanced, "围绕生活中一个具体取舍或约束提出问题，允许用户自由分享经验，不预设压力或心情。", "聊聊{0}，你更看重省时间还是做得舒服一些，通常怎么取舍？"),
            Direction("life-habit", "小尝试与习惯", Balanced, "提出一个很轻量、可自由尝试的情境问题，探讨怎样减少麻烦或增加乐趣。", "如果想让{0}变得轻松一点，你会先改哪一个小步骤？"),
            Direction("life-meaning", "独特体验", Deep, "从用户看重的体验或价值出发，探索一个具体情境中的原因和不同选择。", "关于{0}，哪种小细节会让你觉得这件事更值得做？")
        } },
        { "ideas", new[] {
            Direction("ideas-concept", "概念与解释", Deep, "选择该话题中一个清楚的概念或观点，邀请用户给出定义、解释或自己的理解。", "关于{0}，你觉得最值得先澄清的一个概念是什么？"),
            Direction("ideas-counterexample", "反例与边界", Deep, "提出一个明确的假设、反例或边界情境，请用户比较不同解释，避免虚构名言。", "如果给{0}中的一种常见观点找个反例，你会从什么情境入手？"),
            Direction("ideas-perspective", "视角与价值", Balanced, "从人物、叙述或价值选择的两种视角提出讨论问题，保持开放而友好。", "聊聊{0}，同一件事从不同角色的视角看可能会怎么改变判断？"),
            Direction("ideas-example", "作品与例子", Light, "请用户拿一个熟悉作品或具体例子说明自己的理解，不要求学术回答。", "如果用一个具体故事来说明{0}里的一个观点，你会想到什么？")
        } },
        { "gossip", new[] {
            Direction("gossip-source", "辨别与可信度", Balanced, "若有已授权公开素材，围绕消息来源、已知与未知的事实提问；否则邀请用户分享如何辨别一则趣闻。", "看到一件很有趣的公开消息时，你通常最想核对哪条信息？"),
            Direction("gossip-perspective", "不同看法", Balanced, "邀请用户讨论某类公开趣闻为何会产生不同观点，不生成虚构事件、传闻或第三方私事。", "为什么同一条趣闻，有些人觉得很好玩，有些人却觉得被夸张了？你怎么看？"),
            Direction("gossip-detail", "有趣细节", Light, "请用户分享真实听到的公开趣闻中的一个细节，避免声称掌握未提供的消息。", "最近听到的公开趣闻里，有没有哪个细节让你觉得格外有意思？"),
            Direction("gossip-context", "现象与原因", Deep, "从已提供的公开事实或一般传播现象出发，探讨原因与影响，不编造新闻。", "你觉得一件趣闻容易被广泛传播，更多是因为内容本身还是讲述的方式？")
        } },
        { ChatTopic.CustomId, new[] {
            Direction("custom-detail", "具体细节", Light, "围绕用户填写的主题选择一个具体细节或体验提问。", "关于{0}，你觉得哪个小细节最值得聊聊？"),
            Direction("custom-contrast", "具体比较", Balanced, "围绕主题提出两个明确做法或观点之间的比较，请用户给出理由。", "围绕{0}，你会如何比较两种不同的做法或观点？"),
            Direction("custom-condition", "条件与原因", Deep, "围绕主题提出一个条件变化、反例或具体的因果问题。", "如果改变{0}里的一个关键条件，你最想观察哪种变化？")
        } }
    };

    private static ChatOpeningDirection Direction(string id, string label, int depth, string guide, string fallback)
    { return new ChatOpeningDirection(id, label, depth, guide, fallback); }

    internal static bool IsDirection(string id) { return id != null && Directions.Values.SelectMany(items => items).Any(item => item.Id == id); }

    internal static ChatOpeningDirection Pick(ChatOpeningPlan plan, ChatProactiveSettings settings, ChatOpeningEngagement engagement,
        DateTimeOffset now, string role, string conversation, bool automatic)
    {
        var available = Directions[plan.Topic.Id].Where(item => settings.OpeningDepth != Light || item.Depth <= Balanced).ToList();
        var recent = engagement.Recent(now).Where(item => item.TopicId == plan.Topic.Id).Take(8).ToList();
        var unrejected = available.Where(item => !engagement.DirectionRejectedRecently(item.Id, role, conversation, now)).ToList();
        if (unrejected.Count == 0 && automatic) return null;
        if (unrejected.Count > 0) available = unrejected;
        string last = recent.FirstOrDefault() == null ? null : recent[0].DirectionId;
        if (available.Count > 1 && available.Any(item => item.Id != last)) available = available.Where(item => item.Id != last).ToList();
        return available.OrderByDescending(item =>
        {
            int preference = settings.PersonalizedOpenings ? engagement.PreferenceScore("direction", item.Id, plan.Topic.Id, role, conversation, now) : 0;
            int depth = settings.OpeningDepth == Deep ? item.Depth * 2 : settings.OpeningDepth == Light ? -item.Depth : item.Depth == Balanced ? 2 : 1;
            return preference * 2 + depth - recent.Count(entry => entry.DirectionId == item.Id) * 3;
        }).ThenBy(item => Array.IndexOf(Directions[plan.Topic.Id], item)).First();
    }

    internal static string DomainFocus(ChatOpeningPlan plan)
    {
        string text = plan.Subject ?? "";
        if (plan.Topic.Id == "study")
        {
            if (new[] { "流体", "多相流", "流场", "cfd", "piv", "湍流", "实验" }.Any(word => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0))
                return "专业切入点可在机制、控制变量、尺度、观测方法、模型假设与数据验证中选一项。只提出问题或假设，避免杜撰实验结果、数值和用户进度。";
            if (new[] { "编程", "代码", "算法", "软件" }.Any(text.Contains)) return "可在算法取舍、边界情况、可维护性和验证方法中选一个具体点。";
            return "可从一个明确概念、操作方法、对照或应用条件切入，避免宽泛地询问最近学了什么。";
        }
        if (plan.Topic.Id == "interests")
        {
            if (new[] { "摄影", "拍照", "照片", "拍摄" }.Any(text.Contains)) return "摄影可选构图、光线、视角、色彩、时机或画面叙事中的一个具体维度。";
            if (new[] { "音乐", "古典乐", "歌", "乐曲" }.Any(text.Contains)) return "音乐可选旋律、音色、节奏、演奏版本或作品情绪中的一个具体维度。";
            if (new[] { "电影", "影片", "动漫" }.Any(text.Contains)) return "影视可选人物选择、叙事节奏、镜头语言或情节表达中的一个具体维度。";
            if (new[] { "观星", "星空", "天文" }.Any(text.Contains)) return "观星可选观测条件、星座或天体辨识、视宁度和拍摄方式中的一个具体维度。";
        }
        return "";
    }

    internal static string Improve(string text, ChatOpeningPlan plan)
    {
        if (plan == null || plan.Direction == null || string.IsNullOrWhiteSpace(plan.Subject)) return text;
        // The local check targets generic invitations, not arbitrary semantic judgments.
        bool generic = new[] { "最近有什么", "最近有没有什么", "最近有没有遇到什么", "有什么想聊", "想聊点什么", "有没有碰到什么", "有没有什么新发现", "有没有什么有趣" }.Any(text.Contains) ||
            Regex.IsMatch(text, @"(?:有什么|有没有什么|遇到什么|碰到什么)(?:让你[^？?。]{0,12})?(?:有趣|好玩|新发现|新鲜|趣事|想法|体验)");
        bool substance = new[] { "为什么", "如何", "怎么", "如果", "哪种", "哪个因素", "哪些因素", "什么因素", "区别", "更", "取舍", "影响", "对照", "条件", "验证", "关键", "机制", "构图", "光线", "镜头", "节奏", "版本", "观察", "解释", "证据" }.Any(text.Contains);
        int questions = text.Count(character => character == '?' || character == '？');
        if (questions <= 1 && (!generic || substance) && ChatOpeningPlanner.Relevant(plan, text, focused: true)) return text;
        string fallback = plan.Direction.BackupQuestion.Replace("{0}", plan.Subject);
        return fallback.Length <= 80 ? fallback : "关于" + plan.Subject + "，你最想比较哪两个具体因素？";
    }
}
