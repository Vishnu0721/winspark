using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.AI.Agents.Communication;

public sealed class ActionItemEngine : IActionItemEngine
{
    private readonly IActionItemRepository _actionItemRepository;

    public ActionItemEngine(IActionItemRepository actionItemRepository) =>
        _actionItemRepository = actionItemRepository;

    public async Task<IReadOnlyList<ExtractedActionItem>> ExtractActionItemsAsync(
        IReadOnlyList<ConversationContext> contexts,
        IReadOnlyList<MessageContext> messages,
        CancellationToken cancellationToken = default)
    {
        var items = new List<ExtractedActionItem>();

        foreach (var context in contexts)
        {
            var contextMessages = messages.Where(m => m.ConversationId == context.ContextId).ToList();

            if (contextMessages.Any(m => m.IsMention))
            {
                var item = new ExtractedActionItem
                {
                    AgentId = context.AgentId,
                    SourceConversation = context.ConversationTitle,
                    Title = "Respond to mention",
                    Description = $"You were mentioned in {context.ConversationTitle} on {context.Platform}.",
                    ActionType = "Follow-up",
                    RequiresApproval = true
                };
                items.Add(item);
                await PersistActionItemAsync(item, cancellationToken).ConfigureAwait(false);
            }

            if (context.UnreadCount > 0)
            {
                var item = new ExtractedActionItem
                {
                    AgentId = context.AgentId,
                    SourceConversation = context.ConversationTitle,
                    Title = $"Review {context.UnreadCount} unread message(s)",
                    Description = $"Unread messages in {context.ConversationTitle} on {context.Platform}.",
                    ActionType = "Task",
                    DeadlineUtc = DateTime.UtcNow.AddHours(24),
                    RequiresApproval = true
                };
                items.Add(item);
                await PersistActionItemAsync(item, cancellationToken).ConfigureAwait(false);
            }

            if (contextMessages.Any(m => m.IsHighPriority))
            {
                var item = new ExtractedActionItem
                {
                    AgentId = context.AgentId,
                    SourceConversation = context.ConversationTitle,
                    Title = "Address high-priority message",
                    Description = "A high-priority message requires your attention.",
                    ActionType = "Approval",
                    DeadlineUtc = DateTime.UtcNow.AddHours(4),
                    RequiresApproval = true
                };
                items.Add(item);
                await PersistActionItemAsync(item, cancellationToken).ConfigureAwait(false);
            }

            if (context.ConversationType == "meeting")
            {
                var item = new ExtractedActionItem
                {
                    AgentId = context.AgentId,
                    SourceConversation = context.ConversationTitle,
                    Title = "Send meeting follow-up",
                    Description = $"Capture and distribute action items from {context.ConversationTitle}.",
                    ActionType = "Follow-up",
                    DeadlineUtc = DateTime.UtcNow.AddHours(2),
                    RequiresApproval = true
                };
                items.Add(item);
                await PersistActionItemAsync(item, cancellationToken).ConfigureAwait(false);
            }
        }

        return items;
    }

    public Task<IReadOnlyList<DraftAutomationRule>> CreateDraftAutomationsAsync(
        IReadOnlyList<ExtractedActionItem> actionItems,
        CancellationToken cancellationToken = default)
    {
        var drafts = new List<DraftAutomationRule>();

        foreach (var item in actionItems.Where(a => a.ActionType == "Follow-up"))
        {
            drafts.Add(new DraftAutomationRule
            {
                Name = $"Remind: {item.Title}",
                Description = $"Draft automation for '{item.Title}' — requires user approval before activation",
                Trigger = new AutomationTriggerDefinition
                {
                    TypeId = AutomationTypeIds.TriggerNotificationReceived,
                    Parameters = new() { ["source"] = "communication" }
                },
                Actions =
                [
                    new AutomationActionDefinition
                    {
                        TypeId = AutomationTypeIds.ActionShowNotification,
                        Parameters = new() { ["message"] = $"Follow-up reminder: {item.Title}" }
                    }
                ]
            });
        }

        return Task.FromResult<IReadOnlyList<DraftAutomationRule>>(drafts);
    }

    private async Task PersistActionItemAsync(ExtractedActionItem item, CancellationToken cancellationToken)
    {
        await _actionItemRepository.InsertAsync(new Domain.Entities.ActionItemEntity
        {
            ActionItemId = item.ActionItemId,
            AgentId = item.AgentId,
            SourceConversation = item.SourceConversation,
            Title = item.Title,
            Description = item.Description,
            ActionType = item.ActionType,
            DeadlineUtc = item.DeadlineUtc,
            RequiresApproval = item.RequiresApproval,
            ExtractedAtUtc = item.ExtractedAtUtc
        }, cancellationToken).ConfigureAwait(false);
    }
}
