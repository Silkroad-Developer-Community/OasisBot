using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.Extensions;
using RSBot.Core.Network;
using RSBot.Core.Objects.Party;
using RSBot.Party.Bundle.PartyMatching.Objects;

namespace RSBot.Party.Bundle.PartyMatching;

internal class PartyMatchingBundle
{
    /// <summary>
    ///     Gets or sets the configuration.
    /// </summary>
    /// <value>The configuration.</value>
    public MatchingConfig Config;

    private readonly object _entryLock = new();
    private readonly object _partyListRequestLock = new();
    private uint _id;
    private bool _creatingEntry;
    private bool _autoReformPending;
    private CancellationTokenSource _deletionCts;

    public bool HasMatchingEntry => Id != 0;

    public uint Id
    {
        get
        {
            lock (_entryLock)
                return _id;
        }
    }

    /// <summary>
    ///     Creates the specified settings.
    /// </summary>
    /// <returns><c>true</c> if XXXX, <c>false</c> otherwise.</returns>
    public bool Change()
    {
        var id = Id;
        if (id == 0)
            return false;

        if (Game.Party.HasPendingRequest)
            Game.AcceptanceRequest?.Refuse();

        var flag = GetEntrySettings(Game.Party).GetPartyType();

        var packet = new Packet(0x706A);
        packet.WriteUInt(id);
        packet.WriteUInt(0);

        packet.WriteByte(flag);
        packet.WriteByte(Config.Purpose);
        packet.WriteByte(Config.LevelFrom);
        packet.WriteByte(Config.LevelTo);
        packet.WriteConditonalString(Config.Title);

        var callback = new AwaitCallback(
            response => response.ReadByte() == 1 ? AwaitCallbackResult.Success : AwaitCallbackResult.Fail,
            0xB06A
        );

        PacketManager.SendPacket(packet, PacketDestination.Server, callback);
        callback.AwaitResponse(2000);

        return callback.IsCompleted;
    }

    public bool Create() => Create(autoReform: false);

    public void TryAutoReform() => Create(autoReform: true);

    private bool Create(bool autoReform)
    {
        lock (_entryLock)
        {
            if (!Game.Ready || _id != 0 || (autoReform && !Config.AutoReform))
                return false;

            if (_creatingEntry)
            {
                _autoReformPending |= autoReform;
                return false;
            }

            _creatingEntry = true;
        }

        var proxy = Kernel.Proxy;
        try
        {
            var party = Game.Party;
            if (party.HasPendingRequest)
                Game.AcceptanceRequest?.Refuse();

            var callback = new AwaitCallback(
                response => response.ReadByte() == 1 ? AwaitCallbackResult.Success : AwaitCallbackResult.Fail,
                0xB069
            );

            PacketManager.SendPacket(CreateEntryPacket(party), PacketDestination.Server, callback);
            callback.AwaitResponse(2000);

            return callback.IsCompleted;
        }
        finally
        {
            bool retry;
            lock (_entryLock)
            {
                retry = _autoReformPending;
                _autoReformPending = false;
                _creatingEntry = false;
            }

            if (retry)
            {
                _ = Task.Run(() =>
                {
                    if (ReferenceEquals(proxy, Kernel.Proxy))
                        TryAutoReform();
                });
            }
        }
    }

    public PartySettings GetEntrySettings(RSBot.Core.Objects.Party.Party party)
    {
        return party.IsInParty || HasMatchingEntry
            ? party.Settings
            : new PartySettings(Config.ExperienceAutoShare, Config.ItemAutoShare, Config.AllowInvitations);
    }

    private Packet CreateEntryPacket(RSBot.Core.Objects.Party.Party party)
    {
        var settings = GetEntrySettings(party);
        var packet = new Packet(0x7069);
        packet.WriteUInt(0); //Party Id
        packet.WriteUInt(0);
        packet.WriteByte(settings.GetPartyType());
        packet.WriteByte(Config.Purpose);
        packet.WriteByte(Config.LevelFrom);
        packet.WriteByte(Config.LevelTo);
        packet.WriteConditonalString(Config.Title);
        return packet;
    }

    public void SetCreatedEntry(uint id)
    {
        lock (_entryLock)
        {
            CancelScheduledDeletion();
            _id = id;
            _deletionCts = new CancellationTokenSource();
            _ = ScheduleDeletion(_deletionCts.Token);
        }
    }

    public void SetChangedEntryId(uint id)
    {
        lock (_entryLock)
        {
            if (_id != 0)
                _id = id;
        }
    }

    public void ResetEntry(bool allowAutoReform)
    {
        uint deletedId;
        lock (_entryLock)
        {
            deletedId = _id;
            _id = 0;
            if (!allowAutoReform)
                _autoReformPending = false;

            CancelScheduledDeletion();
        }

        EventManager.FireEvent("OnDeletePartyEntry", deletedId, allowAutoReform);
    }

    private async Task ScheduleDeletion(CancellationToken token)
    {
        try
        {
            await Task.Delay(20 * 60 * 1000, token);
            lock (_entryLock)
            {
                if (!token.IsCancellationRequested)
                    Delete();
            }
        }
        catch (TaskCanceledException) { }
    }

    private void CancelScheduledDeletion()
    {
        _deletionCts?.Cancel();
        _deletionCts?.Dispose();
        _deletionCts = null;
    }

    public void Delete()
    {
        var id = Id;
        if (id == 0)
            return;

        if (Game.Party.HasPendingRequest)
            Game.AcceptanceRequest?.Refuse();

        var packet = new Packet(0x706B);
        packet.WriteUInt(id);
        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    /// <summary>
    ///     Joins the specified identifier.
    /// </summary>
    /// <param name="id">The identifier.</param>
    public bool Join(uint id)
    {
        var packet = new Packet(0x706D);
        packet.WriteUInt(id);

        var joiningResult = 0;
        var callback = new AwaitCallback(
            response =>
            {
                var result = response.ReadByte();
                if (result == 1)
                {
                    // 0 => canceled
                    // 1 => accepted
                    // 2 => didnt answer
                    joiningResult = response.ReadByte();
                    return AwaitCallbackResult.Success;
                }

                return AwaitCallbackResult.Fail;
            },
            0xB06D
        );

        PacketManager.SendPacket(packet, PacketDestination.Server, callback);
        callback.AwaitResponse(10000);

        return callback.IsCompleted && joiningResult == 1;
    }

    /// <summary>
    ///     Requests the party list.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="allowFallback">Confirm a lower page if the requested page no longer exists.</param>
    /// <param name="retryRejectedPage">Try the previous page once if the server refuses the request.</param>
    public PartyList RequestPartyList(byte page = 0, bool allowFallback = false, bool retryRejectedPage = false)
    {
        var proxy = Kernel.Proxy;
        lock (_partyListRequestLock)
        {
            var requestedPage = page;
            var retryRequestedPage = true;
            while (Game.Ready && ReferenceEquals(proxy, Kernel.Proxy))
            {
                var (result, rejected) = RequestPartyListPage(page, allowFallback);
                if (!Game.Ready || !ReferenceEquals(proxy, Kernel.Proxy))
                    return null;

                if (result == null)
                {
                    if (!rejected || !retryRejectedPage || page == 0)
                        return null;

                    retryRejectedPage = false;
                    page--;
                    continue;
                }

                var lastPage = result.PageCount == 0 ? 0 : result.PageCount - 1;
                if (allowFallback && page > lastPage)
                {
                    // Confirm the server's last page with a request for that page.
                    page = (byte)lastPage;
                    continue;
                }

                // A late reply may suggest a smaller list while the original target still exists.
                if (page != requestedPage && requestedPage < result.PageCount && retryRequestedPage)
                {
                    retryRequestedPage = false;
                    page = requestedPage;
                    continue;
                }

                return result;
            }

            return null;
        }
    }

    private (PartyList Page, bool Rejected) RequestPartyListPage(byte page, bool allowFallback)
    {
        var packet = new Packet(0x706C);
        packet.WriteByte(page);

        PartyList partyList = null;
        var callback = new AwaitCallback(
            response =>
            {
                var result = PartyList.FromPacket(response);
                if (result == null)
                    return AwaitCallbackResult.Success; // The server replied and rejected the request.

                var lastPage = result.PageCount == 0 ? 0 : result.PageCount - 1;
                var clampedToLastPage = allowFallback && page > lastPage && result.Page == lastPage;
                if (result.Page != page && !clampedToLastPage)
                    return AwaitCallbackResult.ConditionFailed;

                partyList = result;
                return AwaitCallbackResult.Success;
            },
            0xB06C
        );

        PacketManager.SendPacket(packet, PacketDestination.Server, callback);
        callback.AwaitResponse();

        return callback.IsCompleted ? (partyList, partyList == null) : (null, false);
    }
}
