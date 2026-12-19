using Android.Content;

namespace DesktopPetTimer.Mobile;

internal static class ChatSessions
{
    private static readonly Dictionary<string, ChatConversation> conversations = new();

    internal static ChatConversation For(Context context, PetPose pose)
    {
        if (conversations.TryGetValue(pose.CharacterId, out var existing)) return existing;
        var store = new ChatStorage(context.ApplicationContext!);
        var conversation = new ChatConversation(pose.CharacterId, pose.Character, store, (history, input, now, cancellation) =>
        {
            var messages = ChatProtocol.Messages(pose.Character, store.Persona(pose.CharacterId), history, input, now);
            return ChatProtocol.ReplyAsync(store.Service, store.Model, store.ReadKey(), messages, cancellation);
        });
        conversations.Add(pose.CharacterId, conversation);
        return conversation;
    }
}
