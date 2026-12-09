using RSBot.Core.Event;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Party;

namespace RSBot.Core.Network.Handler.Agent.Party;

internal class PartyUpdateResponse : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0x3864;

    /// <summary>
    ///     Gets or sets the destination.
    /// </summary>
    /// <value>
    ///     The destination.
    /// </value>
    public PacketDestination Destination => PacketDestination.Client;

    /// <summary>
    ///     Handles the packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    public void Invoke(Packet packet)
    {
        PartyUpdateResponseCommon(packet);
    }

    public static void PartyUpdateResponseCommon(Packet packet)
    {
        var type = (PartyUpdateType)packet.ReadByte();

        var party = Game.Party;
        var members = party?.Members;

        switch (type)
        {
            case PartyUpdateType.Dismissed:
                party?.Clear();
                EventManager.FireEvent("OnPartyDismiss");
                break;

            case PartyUpdateType.Joined:
                if (members == null)
                    break;

                var memberJoined = PartyMember.FromPacket(packet);
                lock (members)
                    members.Add(memberJoined);
                EventManager.FireEvent("OnPartyMemberJoin", memberJoined);
                break;

            case PartyUpdateType.Leave:
                var memberIdLeft = packet.ReadUInt();
                var banned = packet.ReadByte() == 0x04;
                var memberLeft = members?.Find(entry => entry.MemberId == memberIdLeft);
                var player = Game.Player;
                var isLocalPlayer =
                    player != null
                    && (
                        memberIdLeft == player.JID
                        || (
                            memberLeft != null
                            && (memberLeft.Name == player.Name || memberLeft.Name == player.JobInformation?.Name)
                        )
                    );
                if (isLocalPlayer)
                {
                    party?.Clear();
                    if (banned && memberLeft != null)
                        EventManager.FireEvent("OnPartyMemberBanned", memberLeft);
                    EventManager.FireEvent("OnPartyDismiss");
                }
                else if (memberLeft != null)
                {
                    lock (members)
                        members.Remove(memberLeft);
                    EventManager.FireEvent(banned ? "OnPartyMemberBanned" : "OnPartyMemberLeave", memberLeft);
                }

                break;

            case PartyUpdateType.Member:
                var memberId = packet.ReadUInt();
                var member = members?.Find(entry => entry.MemberId == memberId);
                if (member == null)
                    break;

                var memberUpdateType = (PartyMemberUpdateType)packet.ReadByte();

                switch (memberUpdateType)
                {
                    case PartyMemberUpdateType.NameRefObjID:
                        member.Name = packet.ReadString();
                        member.ObjectId = packet.ReadUInt();
                        break;

                    case PartyMemberUpdateType.HPMP:
                        member.HealthMana = packet.ReadByte(); //0-A|0-A -> 0%-100%|0%-100%
                        break;

                    case PartyMemberUpdateType.Mastery:
                        member.MasteryId1 = packet.ReadUInt();
                        member.MasteryId2 = packet.ReadUInt();
                        break;

                    case PartyMemberUpdateType.Level:
                        member.Level = packet.ReadByte();
                        break;

                    case PartyMemberUpdateType.Position:

                        member.Position = Position.FromPacketConditional(packet);

                        break;

                    case PartyMemberUpdateType.Guild:
                        member.Guild = packet.ReadString();
                        break;
                }

                EventManager.FireEvent("OnPartyMemberUpdate", member);
                break;

            case PartyUpdateType.Leader:
            case PartyUpdateType.LeaderChange:
                var leaderId = packet.ReadUInt();
                if (party != null)
                    party.Leader = members?.Find(entry => entry.MemberId == leaderId);
                EventManager.FireEvent("OnPartyLeaderChange");
                break;

            default:
                Log.Debug($"Unknow party type:{type} opcode: {packet.Opcode}");
                break;
        }
    }
}
