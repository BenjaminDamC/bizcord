using HotChocolate;
using MessagingService.Contracts;
using MessagingService.Data;
using MessagingService.Domain;
using MessagingService.Messages;
using MessagingService.Messaging;

namespace MessagingService.GraphQL;

/// <summary>
/// GraphQL presentation layer (BFF-style, Task 02 of W47).
///
/// This sits ON TOP OF the existing repository/service layer — it reuses
/// <see cref="IChannelRepository"/>, <see cref="IMessageRepository"/> and
/// <see cref="IChannelMemberRepository"/> unchanged. It exposes a query shape
/// tailored to what a UI needs (channels + their messages + their members) so the
/// frontend can fetch everything for a screen in one round trip, without the
/// domain model or the REST contract dragging on each other.
/// </summary>
public class MessagingQuery
{
    public async Task<IReadOnlyList<ChannelDto>> GetChannels([Service] IChannelRepository channels)
    {
        var all = await channels.GetAllAsync();
        return all.Select(c => new ChannelDto(c.Id, c.Name, c.Description, c.CreatedAt)).ToList();
    }

    public async Task<ChannelDto?> GetChannel(Guid id, [Service] IChannelRepository channels)
    {
        var channel = await channels.GetByIdAsync(id);
        return channel is null
            ? null
            : new ChannelDto(channel.Id, channel.Name, channel.Description, channel.CreatedAt);
    }

    public async Task<IReadOnlyList<MessageDto>> GetMessages(Guid channelId, [Service] IMessageRepository messages)
    {
        var result = await messages.GetByChannelAsync(channelId);
        return result.Select(m => new MessageDto(m.Id, m.ChannelId, m.AuthorId, m.Content, m.CreatedAt)).ToList();
    }

    public async Task<IReadOnlyList<ChannelMemberDto>> GetMembers(
        Guid channelId, [Service] IChannelMemberRepository members)
    {
        var result = await members.GetByChannelAsync(channelId);
        return result.Select(m => m.ToDto()).ToList();
    }
}

public class MessagingMutation
{
    public async Task<ChannelDto> CreateChannel(
        string name, string description, [Service] IChannelRepository channels)
    {
        var channel = new Channel { Name = name, Description = description };
        await channels.AddAsync(channel);
        return new ChannelDto(channel.Id, channel.Name, channel.Description, channel.CreatedAt);
    }

    public async Task<MessageDto> PostMessage(
        Guid channelId,
        Guid authorId,
        string content,
        [Service] IMessageRepository messages,
        [Service] IMessageClient client)
    {
        var message = new Message { ChannelId = channelId, AuthorId = authorId, Content = content };
        await messages.AddAsync(message);

        // Same event the REST endpoint publishes — the presentation layer does not
        // change the domain behaviour, it only changes who is asking.
        await client.PublishAsync(new MessageCreated(
            message.Id, message.ChannelId, message.AuthorId, message.Content, message.CreatedAt));

        return new MessageDto(message.Id, message.ChannelId, message.AuthorId, message.Content, message.CreatedAt);
    }
}
