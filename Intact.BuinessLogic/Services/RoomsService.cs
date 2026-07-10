using Intact.BusinessLogic.Data;
using Intact.BusinessLogic.Data.Enums;
using Intact.BusinessLogic.Data.Models;
using Intact.BusinessLogic.Mappers;
using Intact.BusinessLogic.Models;
using Microsoft.EntityFrameworkCore;

namespace Intact.BusinessLogic.Services;

public interface IRoomsService
{
    Task<IEnumerable<Room>> GetAllAsync(CancellationToken cancellationToken);

    Task<int?> CreateAsync(string title, CancellationToken cancellationToken);

    Task<bool> GetAvailabilityAsync(int id, CancellationToken cancellationToken);

    Task<bool> JoinAsync(int id, CancellationToken cancellationToken);

    Task ExitAsync(int id, CancellationToken cancellationToken);
}

public class RoomsService(AppDbContext appDbContext, IProfileAccessor profileAccessor) : IRoomsService
{
    private const int MaxPlayers = 2;

    public async Task<IEnumerable<Room>> GetAllAsync(CancellationToken cancellationToken)
    {
        return RoomMapper.Map(await appDbContext.Rooms
            .Where(room => room.State == RoomState.Opened)
            .GroupJoin(appDbContext.RoomMembers.Where(m => !m.Archived), room => room.Id,
                roomMember => roomMember.Room.Id,
                (room, roomMembers) => new { room, roomMembers })
            .Where(x => x.roomMembers.Count() < MaxPlayers)
            .Select(x => x.room)
            .ToListAsync(cancellationToken));
    }

    public async Task<int?> CreateAsync(string title, CancellationToken cancellationToken)
    {
        var profileId = await profileAccessor.GetProfileIdAsync();
        var roomDao = new RoomDao
        {
            Title = title,
            CreateDate = DateTime.UtcNow,
            Creator = profileId,
            State = RoomState.Opened,
        };

        await appDbContext.Rooms.AddAsync(roomDao, cancellationToken);
        await AddMemberAsync(profileId, roomDao, cancellationToken);
        await appDbContext.SaveChangesAsync(cancellationToken);
        return roomDao.Id;
    }

    public async Task<bool> GetAvailabilityAsync(int id, CancellationToken cancellationToken)
    {
        var room = await appDbContext.Rooms.FindAsync([id], cancellationToken) ?? throw new KeyNotFoundException();
        return room.State == RoomState.Opened && await GetPlayersCount(id, cancellationToken) < MaxPlayers;
    }

    public async Task<bool> JoinAsync(int id, CancellationToken cancellationToken)
    {
        if (await GetAvailabilityAsync(id, cancellationToken))
        {
            var profileId = await profileAccessor.GetProfileIdAsync();
            var room = await appDbContext.Rooms.FindAsync([id], cancellationToken) ?? throw new KeyNotFoundException();
            await AddMemberAsync(profileId, room, cancellationToken);
            await appDbContext.SaveChangesAsync(cancellationToken);
            return true;
        }

        return false;
    }

    private async Task AddMemberAsync(int profileId, RoomDao room, CancellationToken cancellationToken)
    {
        await ExitAllOtherRoomsAsync(room, profileId, cancellationToken);
        var roomMemberDao = new RoomMemberDao
        {
            Room = room,
            ProfileId = profileId,
            Archived = false,
        };
        await appDbContext.RoomMembers.AddAsync(roomMemberDao, cancellationToken);
    }

    public async Task ExitAsync(int id, CancellationToken cancellationToken)
    {
        var profileId = await profileAccessor.GetProfileIdAsync();
        await appDbContext.RoomMembers
            .Where(x => x.ProfileId == profileId && x.Room.Id == id && !x.Archived)
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.Archived, true), cancellationToken);
        await ArchiveRoomsIfAllMembersArchivedExceptThisRoom(new RoomDao { Id = -1 }, cancellationToken);
        await appDbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task ExitAllOtherRoomsAsync(RoomDao room, int profileId, CancellationToken cancellationToken)
    {
        await appDbContext.RoomMembers
            .Where(x => x.ProfileId == profileId && x.Room.Id != room.Id && !x.Archived)
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.Archived, true), cancellationToken);
        await ArchiveRoomsIfAllMembersArchivedExceptThisRoom(room, cancellationToken);
    }

    private async Task ArchiveRoomsIfAllMembersArchivedExceptThisRoom(RoomDao room, CancellationToken cancellationToken)
    {
        await appDbContext.Rooms
            .Where(r => r.Id != room.Id && !appDbContext.RoomMembers.Any(m => m.Room.Id == r.Id && !m.Archived))
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.State, RoomState.Archived), cancellationToken);
    }

    private Task<int> GetPlayersCount(int id, CancellationToken cancellationToken) =>
        appDbContext.RoomMembers.CountAsync(x => x.Room.Id == id && !x.Archived, cancellationToken);
}