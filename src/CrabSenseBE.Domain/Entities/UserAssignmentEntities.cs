using CrabSenseBE.Domain.Common;

namespace CrabSenseBE.Domain.Entities;

/// <summary>
/// Một dòng phân công một Farm Manager vào một khu.
/// Manager có thể có nhiều dòng cho nhiều khu khác nhau.
/// </summary>
public class FarmManagerAssignment : BaseEntity
{
    public Guid ManagerUserId { get; set; }
    public AppUser? Manager { get; set; }
    public Guid FarmingAreaId { get; set; }
    public FarmingArea? FarmingArea { get; set; }
    /// <summary>Người gán khu, thường là Farm Administrator.</summary>
    public Guid AssignedByUserId { get; set; }
    public AppUser? AssignedBy { get; set; }
}

/// <summary>Một Farm Staff thuộc một manager và cùng khu với manager đó.</summary>
public class FarmStaffAssignment : BaseEntity
{
    public Guid StaffUserId { get; set; }
    public AppUser? Staff { get; set; }
    public Guid ManagerUserId { get; set; }
    public AppUser? Manager { get; set; }
    public Guid FarmingAreaId { get; set; }
    public FarmingArea? FarmingArea { get; set; }
    /// <summary>Người gán, thường là Farm Administrator.</summary>
    public Guid AssignedByUserId { get; set; }
    public AppUser? AssignedBy { get; set; }

    /// <summary>
    /// Changes the farming area and responsible Manager of
    /// this Staff assignment while preserving its identity.
    ///
    /// The application service must validate authorization,
    /// ownership, and destination membership before calling
    /// this method.
    /// </summary>
    public void Reassign(
        Guid farmingAreaId,
        Guid managerUserId,
        Guid assignedByUserId,
        DateTime changedAt)
    {
        if (farmingAreaId == Guid.Empty)
        {
            throw new ArgumentException(
                "A valid farming area is required.",
                nameof(farmingAreaId));
        }

        if (managerUserId == Guid.Empty)
        {
            throw new ArgumentException(
                "A valid responsible Manager is required.",
                nameof(managerUserId));
        }

        if (assignedByUserId == Guid.Empty)
        {
            throw new ArgumentException(
                "A valid assignment actor is required.",
                nameof(assignedByUserId));
        }

        if (managerUserId == StaffUserId)
        {
            throw new ArgumentException(
                "A Staff account cannot be its own Manager.",
                nameof(managerUserId));
        }

        if (changedAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "The reassignment timestamp must be UTC.",
                nameof(changedAt));
        }

        // Preserve an unchanged assignment without modifying
        // its timestamps or assignment actor.
        if (FarmingAreaId == farmingAreaId
            && ManagerUserId == managerUserId)
        {
            return;
        }

        FarmingAreaId = farmingAreaId;
        ManagerUserId = managerUserId;
        AssignedByUserId = assignedByUserId;
        UpdatedAt = changedAt;
    }

}
