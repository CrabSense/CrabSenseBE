using CrabSenseBE.Application.Services;
using FluentAssertions;

namespace CrabSenseBE.UnitTests.Application;

public class RailCaptureFlowTests
{
    private static readonly RailPoint TopLeft = new(100, 400);
    private static readonly RailPoint TopRight = new(500, 400);
    private static readonly RailPoint BottomLeft = new(100, 100);

    [Fact]
    public void Interpolate_ThreeByTwo_UsesCornerFormula()
    {
        RailRig.Interpolate(TopLeft, TopRight, BottomLeft, 0, 0).Should().Be(TopLeft);
        RailRig.Interpolate(TopLeft, TopRight, BottomLeft, 1, 0).Should().Be(TopRight);
        RailRig.Interpolate(TopLeft, TopRight, BottomLeft, 0, 2).Should().Be(BottomLeft);
        RailRig.Interpolate(TopLeft, TopRight, BottomLeft, 1, 1)
            .Should().Be(new RailPoint(500, 250));
    }

    [Fact]
    public void CaptureNow_WhileScheduleRuns_WaitsThenRuns()
    {
        var rig = ReadyRig();
        var now = new DateTime(2026, 11, 28, 8, 0, 0, DateTimeKind.Utc);
        var second = rig.Slots[1].BoxId;

        rig.StartNext(now).Code.Should().Be("BR-79");
        rig.Current!.Kind.Should().Be("scheduled");

        rig.RequestImmediate(RailRole.FarmManager, second, now).Ok.Should().BeTrue();
        rig.Current.Kind.Should().Be("scheduled");

        rig.MarkStoppedAtBox();
        rig.AcceptImage(rig.Current.BoxId!.Value);
        rig.StartNext(now).Ok.Should().BeTrue();
        rig.Current!.Kind.Should().Be("immediate");
        rig.Current.BoxId.Should().Be(second);
    }

    [Fact]
    public void Schedule_WalksEachBoxOnceThenWaitsForTheNextWindow()
    {
        var rig = ReadyRig();
        var boxes = rig.Slots.OrderBy(s => s.Tier).ThenBy(s => s.Column).Select(s => s.BoxId).ToList();
        rig.StartNext(DateTime.UtcNow, true).Ok.Should().BeTrue();
        rig.Current!.BoxId.Should().Be(boxes[0]);
        rig.MarkStoppedAtBox();
        rig.AcceptImage(boxes[0]);
        rig.StartNext(DateTime.UtcNow, true, new[] { boxes[0] }).Ok.Should().BeTrue();
        rig.Current!.BoxId.Should().Be(boxes[1]);
        rig.MarkStoppedAtBox();
        rig.AcceptImage(boxes[1]);
        rig.StartNext(DateTime.UtcNow, true, boxes).Code.Should().Be("BR-90");
        rig.StartNext(DateTime.UtcNow, false).Code.Should().Be("BR-90");
        rig.StartNext(DateTime.UtcNow, true).Ok.Should().BeTrue();
        rig.Current!.BoxId.Should().Be(boxes[0]);
    }

    [Fact]
    public void Immediate_request_is_done_after_the_image_and_failed_when_retries_end()
    {
        var rig = ReadyRig();
        var box = rig.Slots[0].BoxId;
        var now = DateTime.UtcNow;
        rig.RequestImmediate(RailRole.FarmManager, box, now);
        rig.StartNext(now);
        rig.MarkStoppedAtBox();
        rig.AcceptImage(box);
        rig.Waiting.Single().Status.Should().Be("done");

        rig.CaptureRetries = 0;
        rig.RequestImmediate(RailRole.FarmManager, box, now);
        rig.StartNext(now);
        rig.FailCapture();
        rig.Waiting.Single(w => w.Status == "failed").BoxId.Should().Be(box);
    }

    private static RailRig ReadyRig()
    {
        var rig = new RailRig();
        rig.Home();
        rig.SetLimits(RailRole.FarmAdmin, 800, 600).Ok.Should().BeTrue();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = a, Tier = 1, Column = 1 }).Ok.Should().BeTrue();
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = b, Tier = 1, Column = 2 }).Ok.Should().BeTrue();
        rig.ConfirmStop(RailRole.FarmAdmin, a, 120, 200);
        rig.ConfirmStop(RailRole.FarmAdmin, b, 400, 200);
        rig.ResumeSchedule(RailRole.FarmAdmin);
        return rig;
    }
}

public class RailCaptureBusinessTests
{
    [Fact]
    public void Schedule_SkipsPausedBox_ImmediateStillAllowed()
    {
        var rig = HomedRig();
        var box = rig.Slots[0].BoxId;
        rig.PauseBox(RailRole.FarmManager, box, true, "đang lấy cua");
        rig.ScheduledBoxes().Should().BeEmpty();
        rig.RequestImmediate(RailRole.FarmManager, box, DateTime.UtcNow).Ok.Should().BeTrue();
    }

    [Fact]
    public void DisabledBox_IsNotCaptured()
    {
        var rig = HomedRig();
        rig.Slots[0].Enabled = false;
        rig.ScheduledBoxes().Should().BeEmpty();
        rig.RequestImmediate(RailRole.FarmManager, rig.Slots[0].BoxId, DateTime.UtcNow).Code.Should().Be("BR-90");
    }

    [Fact]
    // 2026-12-01 20:01 (+07): vùng mới còn chứa điểm dừng thì giữ nguyên hộp và lịch.
    public void Recalibration_KeepsStopsStillInsideTheZone()
    {
        var rig = HomedRig();
        rig.SetLimits(RailRole.FarmAdmin, 900, 700).Code.Should().Be("BR-76");
        rig.SetLimits(RailRole.FarmAdmin, 120, 200).Ok.Should().BeTrue();
        rig.SchedulePaused.Should().BeFalse();
        rig.Slots.Should().OnlyContain(s => s.StopStatus == "valid");
        rig.ScheduledBoxes().Should().ContainSingle();
    }

    [Fact]
    public void Recalibration_MarksStopsOutsideTheZoneAndPausesSchedule()
    {
        var rig = HomedRig();
        rig.SetLimits(RailRole.FarmAdmin, 100, 700).Code.Should().Be("BR-76");
        rig.SchedulePaused.Should().BeTrue();
        rig.Slots.Should().OnlyContain(s => s.StopStatus == "needs_check");
        rig.ScheduledBoxes().Should().BeEmpty();
    }

    private static RailRig HomedRig()
    {
        var rig = new RailRig();
        rig.Home();
        rig.SetLimits(RailRole.FarmAdmin, 800, 600);
        var box = Guid.NewGuid();
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = box, Tier = 1, Column = 1 });
        rig.ConfirmStop(RailRole.FarmAdmin, box, 120, 200);
        rig.ResumeSchedule(RailRole.FarmAdmin);
        return rig;
    }
}

public class RailCaptureBrTests
{
    [Fact]
    // 2026-11-30 23:43 (+07): điều khiển khung là việc của quản trị viên trại, không phải quản trị hệ thống.
    public void Br73_OnlyFarmAdminCalibratesOrJogs()
    {
        var rig = new RailRig();
        rig.SetLimits(RailRole.FarmManager, 800, 600).Code.Should().Be("BR-73");
        rig.SetLimits(RailRole.SystemAdmin, 800, 600).Code.Should().Be("BR-73");
        rig.ManualMove(RailRole.SystemAdmin).Code.Should().Be("BR-73");
        rig.ManualMove(RailRole.Staff).Code.Should().Be("BR-73");
        rig.ManualMove(RailRole.FarmAdmin).Ok.Should().BeTrue();
    }

    [Fact]
    public void Cancel_when_idle_does_not_fail()
    {
        new RailRig().Cancel(RailRole.FarmAdmin).Ok.Should().BeTrue();
    }

    [Fact]
    public void Br74_MoveRequiresHome()
    {
        var rig = new RailRig();
        rig.SetLimits(RailRole.FarmAdmin, 800, 600);
        rig.StartNext(DateTime.UtcNow).Code.Should().Be("BR-74");
    }

    [Fact]
    public void Br75_StopMaySitOnOriginAndOnTheDeclaredEdge()
    {
        var rig = new RailRig();
        rig.Home();
        rig.SetLimits(RailRole.FarmAdmin, 800, 600);
        var box = Guid.NewGuid();
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = box, Tier = 1, Column = 1 });
        rig.ConfirmStop(RailRole.FarmAdmin, box, 0, 0).Ok.Should().BeTrue();
        rig.ConfirmStop(RailRole.FarmAdmin, box, 800, 600).Ok.Should().BeTrue();
        rig.ConfirmStop(RailRole.FarmAdmin, box, 5, 200).Ok.Should().BeTrue();
        rig.ConfirmStop(RailRole.FarmAdmin, box, -1, 200).Code.Should().Be("BR-75");
        rig.ConfirmStop(RailRole.FarmAdmin, box, 801, 200).Code.Should().Be("BR-75");
    }

    [Fact]
    public void ClearStop_DropsCoordsAndKeepsTheBoxInTheCell()
    {
        var rig = new RailRig();
        rig.SetLimits(RailRole.FarmAdmin, 800, 600);
        var box = Guid.NewGuid();
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = box, Tier = 1, Column = 1 });
        rig.ConfirmStop(RailRole.FarmAdmin, box, 67, 258);
        rig.ClearStop(RailRole.FarmAdmin, box).Ok.Should().BeTrue();
        var slot = rig.Slots.Should().ContainSingle().Subject;
        slot.BoxId.Should().Be(box);
        slot.StopX.Should().BeNull();
        slot.StopZ.Should().BeNull();
        slot.StopStatus.Should().Be("missing");
        rig.ClearStop(RailRole.FarmAdmin, box).Ok.Should().BeTrue();
        rig.ClearStop(RailRole.FarmAdmin, Guid.NewGuid()).Code.Should().Be("BR-88");
        rig.ClearStop(RailRole.FarmManager, box).Code.Should().Be("BR-73");
    }

    [Fact]
    public void Br77_ImageOnlyAfterStopAtThatBox()
    {
        var rig = Homed();
        rig.StartNext(DateTime.UtcNow);
        rig.AcceptImage(rig.Current!.BoxId!.Value).Code.Should().Be("BR-77");
        rig.MarkStoppedAtBox();
        rig.AcceptImage(Guid.NewGuid()).Code.Should().Be("BR-77");
        rig.AcceptImage(rig.Current!.BoxId!.Value).Ok.Should().BeTrue();
    }

    [Fact]
    public void Br78_OneJobAtATime()
    {
        var rig = new RailRig();
        rig.ManualMove(RailRole.FarmAdmin);
        rig.ManualMove(RailRole.FarmAdmin).Code.Should().Be("BR-78");
    }

    [Fact]
    public void Br81_DuplicateWaitingBoxIsMerged()
    {
        var rig = Homed();
        var now = DateTime.UtcNow;
        var box = rig.Slots[0].BoxId;
        rig.RequestImmediate(RailRole.FarmManager, box, now);
        rig.RequestImmediate(RailRole.FarmManager, box, now).Code.Should().Be("BR-81");
        rig.Waiting.Count(w => w.Status == "waiting").Should().Be(1);
    }

    [Fact]
    public void Br82_RequestExpiresAfterFiveMinutes()
    {
        var rig = Homed();
        var box = rig.Slots[0].BoxId;
        var sent = new DateTime(2026, 11, 28, 8, 0, 0, DateTimeKind.Utc);
        rig.RequestImmediate(RailRole.FarmManager, box, sent);
        rig.StartNext(sent.AddMinutes(5).AddSeconds(1));
        rig.Waiting.Single().Status.Should().Be("expired");
        rig.Current!.Kind.Should().Be("scheduled");
    }

    // 2026-11-30 00:55 (+07): trạng thái yêu cầu chụp ngay: đang chụp, đã hủy, hết hạn khi khung đang bận.
    [Fact]
    public void Br82_RequestExpiresEvenWhileTheRailIsBusy()
    {
        var rig = Homed();
        var sent = new DateTime(2026, 11, 28, 8, 0, 0, DateTimeKind.Utc);
        rig.ManualMove(RailRole.FarmAdmin);
        rig.RequestImmediate(RailRole.FarmManager, rig.Slots[0].BoxId, sent);
        rig.StartNext(sent.AddMinutes(6)).Code.Should().Be("BR-78");
        rig.Waiting.Single().Status.Should().Be("expired");
    }

    [Fact]
    public void Br81_CancelledRequestIsKept()
    {
        var rig = Homed();
        var box = rig.Slots[0].BoxId;
        rig.RequestImmediate(RailRole.FarmManager, box, DateTime.UtcNow);
        var id = rig.Waiting.Single().Id;
        rig.CancelAsk(RailRole.FarmManager, id).Ok.Should().BeTrue();
        rig.Waiting.Single().Status.Should().Be("cancelled");
        rig.CancelAsk(RailRole.FarmManager, id).Ok.Should().BeFalse();
        rig.RequestImmediate(RailRole.FarmManager, box, DateTime.UtcNow).Code.Should().Be("BR-82");
        rig.Waiting.Count(w => w.Status == "waiting").Should().Be(1);
    }

    [Fact]
    public void Br77_RequestIsCapturingOnceTheCameraStopsAtTheBox()
    {
        var rig = Homed();
        var box = rig.Slots[0].BoxId;
        var now = DateTime.UtcNow;
        rig.RequestImmediate(RailRole.FarmManager, box, now);
        rig.StartNext(now);
        rig.Waiting.Single().Status.Should().Be("moving");
        rig.MarkStoppedAtBox();
        rig.Waiting.Single().Status.Should().Be("capturing");
        rig.AcceptImage(box);
        rig.Waiting.Single().Status.Should().Be("done");
    }

    [Fact]
    public void Br83_OnlyFarmManagerRequestsImmediateCapture()
    {
        var rig = Homed();
        rig.RequestImmediate(RailRole.FarmAdmin, rig.Slots[0].BoxId, DateTime.UtcNow).Code.Should().Be("BR-83");
    }

    [Fact]
    public void Br84_TwoRetriesThenRecordGap()
    {
        var rig = Homed();
        rig.StartNext(DateTime.UtcNow);
        rig.FailCapture().Ok.Should().BeTrue();
        rig.FailCapture().Ok.Should().BeTrue();
        rig.FailCapture().Ok.Should().BeFalse();
        rig.Current.Should().BeNull();
    }

    [Fact]
    public void Br85_MotionFaultRequiresHomeBeforeNextMove()
    {
        var rig = Homed();
        rig.StartNext(DateTime.UtcNow);
        rig.MotionFault().Code.Should().Be("BR-85");
        rig.StartNext(DateTime.UtcNow).Code.Should().Be("BR-74");
        rig.Home();
        rig.StartNext(DateTime.UtcNow).Ok.Should().BeTrue();
    }

    [Fact]
    public void Br86_LostServerFinishesCurrentBoxThenStops()
    {
        var rig = Homed();
        rig.StartNext(DateTime.UtcNow);
        rig.MarkStoppedAtBox();
        rig.KioskLostServer().Code.Should().Be("BR-86");
        rig.Current.Should().BeNull();
        rig.IsHomed.Should().BeFalse();
        rig.SchedulePaused.Should().BeTrue();
        rig.StartNext(DateTime.UtcNow).Code.Should().Be("BR-74");
    }

    [Fact]
    public void LostWhileMoving_KeepsTheFailedRequestAndReleasesTheJob()
    {
        var rig = Homed();
        var box = rig.Slots[0].BoxId;
        rig.RequestImmediate(RailRole.FarmManager, box, DateTime.UtcNow);
        rig.StartNext(DateTime.UtcNow);
        rig.KioskLostServer();
        rig.Current.Should().BeNull();
        rig.IsHomed.Should().BeFalse();
        rig.Waiting.Should().ContainSingle(x => x.Status == "failed" && x.BoxId == box);
    }

    [Fact]
    public void Br87_OneBoxOneCell()
    {
        var rig = new RailRig();
        var box = Guid.NewGuid();
        rig.AssignSlot(RailRole.Staff, new RailSlot { BoxId = box, Tier = 1, Column = 1 }).Code.Should().Be("BR-87");
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = box, Tier = 1, Column = 1 });
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = box, Tier = 2, Column = 1 }).Code.Should().Be("BR-87");
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = Guid.NewGuid(), Tier = 1, Column = 1 }).Code.Should().Be("BR-87");
    }

    [Fact]
    public void Br88_MovingABoxNeedsRecheck()
    {
        var rig = Homed();
        var box = rig.Slots[0].BoxId;
        rig.MoveSlot(RailRole.FarmAdmin, box, 2, 1).Code.Should().Be("BR-88");
        rig.Slots.Single().StopStatus.Should().Be("needs_check");
        rig.RequestImmediate(RailRole.FarmManager, box, DateTime.UtcNow).Code.Should().Be("BR-88");
    }

    [Fact]
    public void Br89_PauseRequiresReason()
    {
        var rig = Homed();
        var box = rig.Slots[0].BoxId;
        rig.PauseBox(RailRole.FarmManager, box, true, "  ").Code.Should().Be("BR-89");
        rig.PauseBox(RailRole.FarmAdmin, box, true, "lý do").Code.Should().Be("BR-89");
        rig.PauseBox(RailRole.FarmManager, box, true, "lấy mẫu").Ok.Should().BeTrue();
    }

    [Fact]
    public void Corners_FillTheMiddleStop()
    {
        var rig = new RailRig();
        rig.SetLimits(RailRole.FarmAdmin, 800, 600);
        var topLeft = Guid.NewGuid();
        var topRight = Guid.NewGuid();
        var bottomLeft = Guid.NewGuid();
        var middle = Guid.NewGuid();
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = topLeft, Tier = 0, Column = 0 });
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = topRight, Tier = 0, Column = 1 });
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = bottomLeft, Tier = 2, Column = 0 });
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = middle, Tier = 1, Column = 1 });
        rig.ConfirmStop(RailRole.FarmAdmin, topLeft, 100, 400);
        rig.ConfirmStop(RailRole.FarmAdmin, topRight, 500, 400);
        rig.ConfirmStop(RailRole.FarmAdmin, bottomLeft, 100, 100);
        rig.FillFromCorners(RailRole.FarmAdmin).Ok.Should().BeTrue();
        var slot = rig.Slots.Single(s => s.BoxId == middle);
        slot.StopX.Should().Be(500);
        slot.StopZ.Should().Be(250);
        slot.StopStatus.Should().Be("valid");
    }

    [Fact]
    public void ThirdFailure_KeepsTheGapAfterTheJobClears()
    {
        var rig = Homed();
        rig.StartNext(DateTime.UtcNow);
        rig.FailCapture();
        rig.FailCapture();
        rig.FailCapture().Ok.Should().BeFalse();
        rig.Current.Should().BeNull();
        rig.GapOpen.Should().BeTrue();
    }

    private static RailRig Homed()
    {
        var rig = new RailRig();
        rig.Home();
        rig.SetLimits(RailRole.FarmAdmin, 800, 600);
        var box = Guid.NewGuid();
        rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = box, Tier = 1, Column = 1 });
        rig.ConfirmStop(RailRole.FarmAdmin, box, 120, 200);
        rig.ResumeSchedule(RailRole.FarmAdmin);
        return rig;
    }
}

// 2026-12-01 22:00 (+07): máy chủ chuyển hộ bốn góc giữa web và controller.
public class RailCornerStoreTests
{
    [Fact]
    public void NewCornersReachTheKioskOnceAndExpire()
    {
        var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var store = new RailCornerStore(() => now);
        var rail = Guid.NewGuid();

        store.Write(rail, "0,0;;;").Should().BeFalse();
        store.Exchange(rail, ";;;").Should().BeNull();
        store.Write(rail, "0,0;;;").Should().BeTrue();
        store.Current(rail).Should().Be("0,0;;;");
        store.Exchange(rail, ";;;").Should().Be("0,0;;;");
        store.Exchange(rail, "0,0;;;").Should().BeNull();

        // controller khởi động lại: góc mất, không được đẩy lại góc cũ
        store.Exchange(rail, ";;;").Should().BeNull();
        store.Current(rail).Should().Be(";;;");

        store.Write(rail, "1,1;;;");
        now += RailCornerStore.PendingFor;
        store.Exchange(rail, ";;;").Should().BeNull();
        store.Current(rail).Should().Be(";;;");
    }

    [Theory]
    [InlineData(";;;", true)]
    [InlineData("0,0;0,450;630.5,450;-1,0", true)]
    [InlineData("0,0", false)]
    [InlineData("a,b;;;", false)]
    [InlineData(";;;\n", false)]
    [InlineData("0,0;;;;", false)]
    public void OnlyFourPointsAreAccepted(string text, bool valid)
        => RailCornerStore.IsValid(text).Should().Be(valid);
}
