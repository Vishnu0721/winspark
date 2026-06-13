using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

public static class ConversationCertificationScenarioBank
{
    public static IReadOnlyList<ConversationCertificationScenario> All { get; } = Build();

    private static IReadOnlyList<ConversationCertificationScenario> Build()
    {
        var scenarios = new List<ConversationCertificationScenario>();
        scenarios.AddRange(InvoiceScenarios());
        scenarios.AddRange(MeetingScenarios());
        scenarios.AddRange(TaskScenarios());
        scenarios.AddRange(QuestionScenarios());
        scenarios.AddRange(RequestScenarios());
        scenarios.AddRange(GreetingScenarios());
        scenarios.AddRange(SupportScenarios());
        scenarios.AddRange(FollowUpScenarios());
        scenarios.AddRange(StatusScenarios());
        return scenarios;
    }

    private static IEnumerable<ConversationCertificationScenario> InvoiceScenarios() =>
    [
        Scenario("inv-01", "Invoice", "Can you send the invoice?", "Invoice", "Invoice Discussion",
            "I'll send the latest invoice shortly.", "Thanks for the update.", ["invoice"]),
        Scenario("inv-02", "Invoice", "Please share the bill for March.", "Invoice", "Invoice Discussion",
            "I'll send the March bill today.", "Understood.", ["bill", "march"]),
        Scenario("inv-03", "Invoice", "Need the payment receipt ASAP.", "Invoice", "Invoice Discussion",
            "I'll send the payment receipt shortly.", "Sounds good.", ["receipt", "payment"]),
        Scenario("inv-04", "Invoice", "Where is the invoice for project Alpha?", "Invoice", "Invoice Discussion",
            "I'll locate the project Alpha invoice and send it.", "Okay.", ["invoice", "alpha"]),
        Scenario("inv-05", "Invoice", "Could you email the invoice copy?", "Invoice", "Invoice Discussion",
            "I'll email the invoice copy today.", "Noted.", ["invoice", "email"]),
        Scenario("inv-06", "Invoice", "Invoice still pending?", "Invoice", "Invoice Discussion",
            "I'm preparing the invoice and will send it today.", "Sure.", ["invoice"]),
        Scenario("inv-07", "Invoice", "Send updated invoice with tax.", "Invoice", "Invoice Discussion",
            "I'll send the updated invoice including tax.", "Thanks.", ["invoice", "tax"]),
        Scenario("inv-08", "Invoice", "Please forward last month's invoice.", "Invoice", "Invoice Discussion",
            "I'll forward last month's invoice shortly.", "Got it.", ["invoice"])
    ];

    private static IEnumerable<ConversationCertificationScenario> MeetingScenarios() =>
    [
        Scenario("mtg-01", "Meeting", "Meeting tomorrow?", "Meeting", "Meeting Discussion",
            "Tomorrow works. What time suits you?", "Understood.", ["tomorrow", "time"]),
        Scenario("mtg-02", "Meeting", "Can we schedule a call this week?", "Meeting", "Meeting Discussion",
            "Yes, I can schedule a call this week. What day works?", "Okay.", ["call", "week"]),
        Scenario("mtg-03", "Meeting", "Are you free for a Teams meeting Friday?", "Meeting", "Meeting Discussion",
            "Friday works for a Teams meeting. What time?", "Sure.", ["friday", "meeting"]),
        Scenario("mtg-04", "Meeting", "Let's book the project review meeting.", "Meeting", "Meeting Discussion",
            "I'll book the project review meeting. Preferred time?", "Noted.", ["meeting", "review"]),
        Scenario("mtg-05", "Meeting", "Calendar invite for Monday?", "Meeting", "Meeting Discussion",
            "I'll send a calendar invite for Monday.", "Thanks.", ["monday", "calendar"]),
        Scenario("mtg-06", "Meeting", "Zoom at 3pm tomorrow?", "Meeting", "Meeting Discussion",
            "Tomorrow at 3pm works for Zoom.", "Sounds good.", ["tomorrow", "zoom"]),
        Scenario("mtg-07", "Meeting", "When can we meet about the budget?", "Meeting", "Meeting Discussion",
            "I can meet about the budget tomorrow afternoon. Does that work?", "Understood.", ["budget", "meet"]),
        Scenario("mtg-08", "Meeting", "Reschedule our sync to next week.", "Meeting", "Meeting Discussion",
            "I'll reschedule our sync to next week.", "Okay.", ["next", "week"])
    ];

    private static IEnumerable<ConversationCertificationScenario> TaskScenarios() =>
    [
        Scenario("task-01", "Task", "Please send the report by Friday.", "Task", "Project Discussion",
            "I'll send the report by Friday.", "Thanks for the update.", ["report", "friday"]),
        Scenario("task-02", "Task", "Review the document and share feedback.", "Task", "Project Discussion",
            "I'll review the document and share feedback today.", "Understood.", ["review", "document"]),
        Scenario("task-03", "Task", "Update the spreadsheet before EOD.", "Task", "Project Discussion",
            "I'll update the spreadsheet before end of day.", "Sure.", ["spreadsheet"]),
        Scenario("task-04", "Task", "Please prepare the milestone summary.", "Task", "Project Discussion",
            "I'll prepare the milestone summary today.", "Noted.", ["milestone"]),
        Scenario("task-05", "Task", "Send the deliverable to the client.", "Task", "Project Discussion",
            "I'll send the deliverable to the client shortly.", "Okay.", ["deliverable", "client"]),
        Scenario("task-06", "Task", "Complete the sprint tasks today.", "Task", "Project Discussion",
            "I'll complete the sprint tasks today.", "Sounds good.", ["sprint"]),
        Scenario("task-07", "Task", "Please upload the signed contract.", "Task", "Project Discussion",
            "I'll upload the signed contract today.", "Thanks.", ["contract"]),
        Scenario("task-08", "Task", "Share the project timeline draft.", "Task", "Project Discussion",
            "I'll share the project timeline draft shortly.", "Got it.", ["timeline", "project"])
    ];

    private static IEnumerable<ConversationCertificationScenario> QuestionScenarios() =>
    [
        Scenario("q-01", "Question", "What time is the meeting?", "Meeting", "Meeting Discussion",
            "The meeting is at 3pm tomorrow.", "Understood.", ["time", "meeting"]),
        Scenario("q-02", "Question", "When will the invoice be ready?", "Invoice", "Invoice Discussion",
            "The invoice will be ready today.", "Okay.", ["invoice", "ready"]),
        Scenario("q-03", "Question", "Are you available this afternoon?", "Question", "General",
            "Yes, I'm available this afternoon.", "Sure.", ["available", "afternoon"]),
        Scenario("q-04", "Question", "How is the project going?", "Question", "Project Discussion",
            "The project is on track; I'll share a status update.", "Noted.", ["project"]),
        Scenario("q-05", "Question", "Did you receive my last message?", "Question", "General",
            "Yes, I received your last message.", "Thanks.", ["received", "message"]),
        Scenario("q-06", "Question", "What is the deadline for the report?", "Task", "Project Discussion",
            "The report deadline is Friday.", "Sounds good.", ["deadline", "report"])
    ];

    private static IEnumerable<ConversationCertificationScenario> RequestScenarios() =>
    [
        Scenario("req-01", "Request", "Can you call me when free?", "Request", "General",
            "I'll call you when I'm free this afternoon.", "Understood.", ["call"]),
        Scenario("req-02", "Request", "Could you check the shipment status?", "Request", "General",
            "I'll check the shipment status and update you.", "Okay.", ["shipment", "status"]),
        Scenario("req-03", "Request", "Can you approve the purchase order?", "Request", "General",
            "I'll review and approve the purchase order today.", "Sure.", ["purchase", "approve"]),
        Scenario("req-04", "Request", "Please confirm attendance for the workshop.", "Task", "General",
            "I'll confirm attendance for the workshop.", "Noted.", ["workshop", "confirm"]),
        Scenario("req-05", "Request", "Could you share the contact details?", "Request", "General",
            "I'll share the contact details shortly.", "Thanks.", ["contact"]),
        Scenario("req-06", "Request", "Can you join the client call?", "Request", "Meeting Discussion",
            "I'll join the client call.", "Sounds good.", ["client", "call"])
    ];

    private static IEnumerable<ConversationCertificationScenario> GreetingScenarios() =>
    [
        Scenario("gr-01", "Greeting", "Hi", "Greeting", "Personal Discussion",
            "Hi! How can I help you today?", "Understood.", []),
        Scenario("gr-02", "Greeting", "Hello there", "Greeting", "Personal Discussion",
            "Hello! Hope you're doing well.", "Okay.", []),
        Scenario("gr-03", "Greeting", "Good morning", "Greeting", "Personal Discussion",
            "Good morning! How can I assist?", "Sure.", []),
        Scenario("gr-04", "Greeting", "Hey, how are you?", "Greeting", "Personal Discussion",
            "Hey! I'm doing well, thanks for asking.", "Noted.", []),
        Scenario("gr-05", "Greeting", "Good evening", "Greeting", "Personal Discussion",
            "Good evening! How can I help?", "Thanks.", [])
    ];

    private static IEnumerable<ConversationCertificationScenario> SupportScenarios() =>
    [
        Scenario("sup-01", "Support", "The app is not working.", "Support", "Support Discussion",
            "Sorry about the app issue — I'll help troubleshoot right away.", "Understood.", ["app", "issue"]),
        Scenario("sup-02", "Support", "I need help with login.", "Support", "Support Discussion",
            "I'll help you with the login issue.", "Okay.", ["login", "help"]),
        Scenario("sup-03", "Support", "There's a problem with the payment page.", "Support", "Support Discussion",
            "I'll investigate the payment page problem.", "Sure.", ["payment", "problem"]),
        Scenario("sup-04", "Support", "System error when uploading files.", "Support", "Support Discussion",
            "I'll look into the upload system error.", "Noted.", ["upload", "error"]),
        Scenario("sup-05", "Support", "Help — the dashboard is broken.", "Support", "Support Discussion",
            "I'll fix the dashboard issue and update you.", "Thanks.", ["dashboard"]),
        Scenario("sup-06", "Support", "Having an issue with the API integration.", "Support", "Support Discussion",
            "I'll review the API integration issue.", "Sounds good.", ["api", "integration"])
    ];

    private static IEnumerable<ConversationCertificationScenario> FollowUpScenarios() =>
    [
        FollowUpScenario("fu-01", "Any update?", "invoice", "I'll send the invoice today.",
            "I mentioned earlier I'd send the invoice today — still working on it and will share shortly.",
            "Thanks for the update."),
        FollowUpScenario("fu-02", "Following up on the meeting.", "meeting", "I'll confirm the meeting time.",
            "I'm still confirming the meeting time and will let you know shortly.",
            "Understood."),
        FollowUpScenario("fu-03", "Status on the report?", "report", "I'll send the report by Friday.",
            "The report is in progress — I'll send it by Friday as promised.",
            "Okay."),
        FollowUpScenario("fu-04", "Any update on the invoice?", "invoice", "I'll send it today.",
            "I'm still preparing the invoice and will send it today.",
            "Sure."),
        FollowUpScenario("fu-05", "Reminder about the contract.", "contract", "I'll upload the contract today.",
            "I'm uploading the contract today as discussed.",
            "Noted."),
        FollowUpScenario("fu-06", "Following up — did you send the file?", "file", "I'll send the file this afternoon.",
            "I haven't sent the file yet — I'll share it this afternoon.",
            "Sounds good."),
        FollowUpScenario("fu-07", "Any news on the delivery?", "delivery", "I'll check delivery status today.",
            "I'm checking the delivery status and will update you today.",
            "Thanks."),
        FollowUpScenario("fu-08", "Just checking in on the proposal.", "proposal", "I'll share the proposal tomorrow.",
            "I'm finalizing the proposal and will share it tomorrow.",
            "Understood.")
    ];

    private static IEnumerable<ConversationCertificationScenario> StatusScenarios() =>
    [
        Scenario("st-01", "Status", "Project is delayed — heads up.", "Information", "Project Discussion",
            "Thanks for the heads up on the project delay. What's the revised timeline?", "Okay.", ["project", "delay"]),
        Scenario("st-02", "Status", "Shipment left the warehouse.", "Information", "General",
            "Great — thanks for confirming the shipment left the warehouse.", "Understood.", ["shipment"]),
        Scenario("st-03", "Status", "Approved your request.", "Information", "General",
            "Thank you for approving my request.", "Sure.", ["approved", "request"]),
        Scenario("st-04", "Status", "The meeting is confirmed for 2pm.", "Information", "Meeting Discussion",
            "Thanks — I'll be there for the 2pm meeting.", "Noted.", ["meeting", "2pm"]),
        Scenario("st-05", "Status", "Invoice paid — thank you.", "Information", "Invoice Discussion",
            "Thank you for confirming the invoice is paid.", "Thanks.", ["invoice", "paid"])
    ];

    private static ConversationCertificationScenario Scenario(
        string id,
        string category,
        string input,
        string intent,
        string topic,
        string validReply,
        string invalidReply,
        IReadOnlyList<string> mustContain) =>
        new()
        {
            Id = id,
            Category = category,
            InputMessage = input,
            ExpectedIntent = intent,
            ExpectedTopic = topic,
            ValidReplyExample = validReply,
            InvalidReplyExample = invalidReply,
            ReplyMustContain = mustContain
        };

    private static ConversationCertificationScenario FollowUpScenario(
        string id,
        string input,
        string topicKeyword,
        string priorCommitment,
        string validReply,
        string invalidReply) =>
        new()
        {
            Id = id,
            Category = "FollowUp",
            InputMessage = input,
            ExpectedIntent = "FollowUp",
            ExpectedTopic = topicKeyword.Contains("invoice", StringComparison.Ordinal) ? "Invoice Discussion" : "General",
            ValidReplyExample = validReply,
            InvalidReplyExample = invalidReply,
            ReplyMustContain = [topicKeyword],
            PriorCommitment = priorCommitment,
            PriorTopic = topicKeyword
        };
}
