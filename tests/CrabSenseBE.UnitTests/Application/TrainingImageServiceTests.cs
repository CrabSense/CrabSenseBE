using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

// 2026-12-03 18:45 (+07): ảnh huấn luyện cua lột lên Drive, thư mục 11_DuLieuHuanLuyen (System Admin quản lý).
public class TrainingImageServiceTests
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IMediaStorageService> _storage = new();
    private readonly List<(string Folder, string Name)> _stored = [];
    private readonly List<string> _deleted = [];
    private int _counter;

    public TrainingImageServiceTests()
    {
        _storage.SetupGet(x => x.ProviderName).Returns("GoogleDrive");
        _storage.Setup(x => x.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<CancellationToken>(), true))
            .Callback<Stream, string, string, string, CancellationToken, bool>((_, name, _, folder, _, _) => _stored.Add((folder, name)))
            .ReturnsAsync(() => new MediaUploadResult("drive-" + (++_counter), "https://drive/view", null, null, 6));
        _storage.Setup(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (Stream)new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 1, 2]));
        _storage.Setup(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, CancellationToken>((key, _) => _deleted.Add(key)).Returns(Task.CompletedTask);
    }

    private TrainingImageService Create()
    {
        var user = new Mock<ICurrentUserService>();
        user.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
        return new(new UnitOfWork(_db), _storage.Object, user.Object);
    }

    private static MemoryStream Jpeg() => new([0xFF, 0xD8, 0xFF, 0xE0, 1, 2]);

    [Theory]
    [InlineData("molt", "11_DuLieuHuanLuyen/Lot", "lot_")]
    [InlineData("NORMAL", "11_DuLieuHuanLuyen/BinhThuong", "binh_thuong_")]
    [InlineData("none", "11_DuLieuHuanLuyen/KhongCua", "khong_cua_")] // 2026-12-03 19:30: nhãn mới
    public async Task A_picture_goes_to_the_folder_of_its_label(string label, string folder, string prefix)
    {
        var result = await Create().UploadAsync(label, "BOX 84", Jpeg());

        _stored.Should().ContainSingle().Which.Folder.Should().Be(folder);
        _stored[0].Name.Should().StartWith(prefix).And.EndWith("_BOX-84.jpg");
        result.FileName.Should().Be(_stored[0].Name);
        result.Note.Should().Be("BOX-84");
        (await _db.MediaAssets.SingleAsync()).BoxId.Should().BeNull();
    }

    [Theory]
    [InlineData("other")]
    [InlineData(null)]
    public async Task An_unknown_label_is_refused_before_anything_is_stored(string? label)
    {
        await FluentActions.Awaiting(() => Create().UploadAsync(label, null, Jpeg())).Should().ThrowAsync<AppException>();
        _stored.Should().BeEmpty();
    }

    [Fact]
    public async Task Only_a_jpeg_under_three_megabytes_is_accepted()
    {
        await FluentActions.Awaiting(() => Create().UploadAsync("molt", null, new MemoryStream([1, 2, 3, 4, 5])))
            .Should().ThrowAsync<AppException>().WithMessage("*JPEG*");
        await FluentActions.Awaiting(() => Create().UploadAsync("molt", null, new MemoryStream([])))
            .Should().ThrowAsync<AppException>();
        var big = new byte[TrainingImageService.MaxBytes + 1];
        big[0] = 0xFF; big[1] = 0xD8; big[2] = 0xFF;
        await FluentActions.Awaiting(() => Create().UploadAsync("molt", null, new MemoryStream(big)))
            .Should().ThrowAsync<AppException>().WithMessage("*3 MB*");
        _stored.Should().BeEmpty();
    }

    [Fact]
    public async Task Summary_and_list_count_each_label_and_ignore_other_pictures()
    {
        var service = Create();
        await service.UploadAsync("molt", null, Jpeg());
        await service.UploadAsync("molt", "a", Jpeg());
        await service.UploadAsync("normal", null, Jpeg());
        await service.UploadAsync("none", null, Jpeg());
        _db.MediaAssets.Add(new MediaAsset { Notes = "rail-run:abc", FileName = "x.jpg", StorageKey = "k" });
        await _db.SaveChangesAsync();

        (await service.SummaryAsync()).Should().Be(new TrainingSummaryDto(1, 2, 1));
        (await service.ListAsync(null)).Should().HaveCount(4);
        (await service.ListAsync("none")).Should().ContainSingle().Which.Label.Should().Be("none");
        (await service.ListAsync("molt")).Should().HaveCount(2).And.OnlyContain(x => x.Label == "molt");
        (await service.ListAsync("normal", 0, 1)).Should().ContainSingle();
        await FluentActions.Awaiting(() => service.ListAsync("zzz")).Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task Relabel_moves_the_picture_to_the_other_folder_and_removes_the_old_file()
    {
        var service = Create();
        var made = await service.UploadAsync("normal", "BOX-1", Jpeg());

        var moved = await service.RelabelAsync(made.Id, "molt");

        moved.Label.Should().Be("molt");
        moved.FileName.Should().StartWith("lot_").And.EndWith("_BOX-1.jpg");
        _stored.Last().Folder.Should().Be("11_DuLieuHuanLuyen/Lot");
        _deleted.Should().Equal("drive-1");
        var row = await _db.MediaAssets.SingleAsync();
        row.StorageKey.Should().Be("drive-2");
        row.Notes.Should().Be("training:molt:BOX-1");
        (await service.SummaryAsync()).Should().Be(new TrainingSummaryDto(0, 1, 0));

        var none = await service.RelabelAsync(made.Id, "none");
        none.FileName.Should().StartWith("khong_cua_").And.EndWith("_BOX-1.jpg");
        _stored.Last().Folder.Should().Be("11_DuLieuHuanLuyen/KhongCua");
        (await service.RelabelAsync(made.Id, "molt")).Label.Should().Be("molt");
        _stored.Should().HaveCount(4);
    }

    // 2026-12-03 19:25 (+07): Drive từ chối xóa (403) thì ảnh vẫn biến khỏi danh sách.
    [Fact]
    public async Task Delete_still_removes_the_record_when_drive_refuses()
    {
        var service = Create();
        var made = await service.UploadAsync("molt", null, Jpeg());
        _storage.Setup(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(AppException.Forbidden("Drive 403"));

        await service.DeleteAsync(made.Id);

        (await _db.MediaAssets.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Delete_removes_only_training_pictures()
    {
        var service = Create();
        var made = await service.UploadAsync("molt", null, Jpeg());
        var rail = new MediaAsset { Notes = "rail-run:abc", FileName = "x.jpg", StorageKey = "rail-key" };
        _db.MediaAssets.Add(rail);
        await _db.SaveChangesAsync();

        await service.DeleteAsync(made.Id);
        _deleted.Should().Equal("drive-1");
        (await _db.MediaAssets.CountAsync()).Should().Be(1);
        await FluentActions.Awaiting(() => service.DeleteAsync(rail.Id)).Should().ThrowAsync<AppException>();
        await FluentActions.Awaiting(() => service.DeleteAsync(Guid.NewGuid())).Should().ThrowAsync<AppException>();
        _deleted.Should().Equal("drive-1");
    }

    [Fact]
    public async Task Open_streams_the_stored_file()
    {
        var made = await Create().UploadAsync("normal", null, Jpeg());
        await using var stream = await Create().OpenAsync(made.Id);
        stream.Length.Should().Be(6);
        _storage.Verify(x => x.DownloadAsync("drive-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Notes_keep_only_safe_characters()
        => TrainingImageService.CleanNote("  BOX-0084 / cua!! ").Should().Be("BOX-0084---cua");
}
