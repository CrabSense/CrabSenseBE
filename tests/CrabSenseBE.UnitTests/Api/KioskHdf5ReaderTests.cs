using System.Security.Cryptography;
using System.Security.Claims;
using System.Text.Json;
using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Kiosk;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;

namespace CrabSenseBE.UnitTests.Api;

public sealed class KioskHdf5ReaderTests
{
    [Fact]
    public void Canonical_archive_round_trips_exact_rows_and_has_stable_bytes()
    {
        KioskHdf5Reader.Sample[] samples =
        [
            new(1734300000000, "sensor", "Controller-1", "Nhiệt độ", 26.25, "°C", 1, "event-1"),
            new(1734300060000, "ups", "UPS-1", "battery", 98.5, "%", 2, "event-2")
        ];
        using var first = new MemoryStream();
        using var second = new MemoryStream();
        KioskHdf5Reader.WriteCanonical(first, samples);
        KioskHdf5Reader.WriteCanonical(second, samples);
        Assert.Equal(first.ToArray(), second.ToArray());

        using var read = new MemoryStream(first.ToArray());
        var rows = KioskHdf5Reader.Read(read);
        Assert.Equal(samples.Length, rows.Count);
        Assert.Equal("Nhiệt độ", rows[0].SensorCode);
        Assert.Equal("°C", rows[0].Unit);
        Assert.Equal(98.5, rows[1].Value);
        Assert.Equal(1734300060000, rows[1].MeasuredAt.ToUnixTimeMilliseconds());
    }

    [Fact]
    public void Canonical_archive_rejects_text_with_an_embedded_terminator()
    {
        using var stream = new MemoryStream();
        Assert.Throws<AppException>(() => KioskHdf5Reader.WriteCanonical(stream,
            [new(0, "sensor", "Controller-1", "pH\0stale", 7, "pH", 1, "event")]));
    }

    [Fact]
    public async Task Kiosk_retry_stores_one_file_and_admin_can_view_and_download_it()
    {
        var dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(dbOptions);
        var kiosk = new FarmKiosk { Code = "KIOSK-014", FarmingAreaId = Guid.NewGuid() };
        db.FarmKiosks.Add(kiosk);
        await db.SaveChangesAsync();
        var sessions = new Mock<IKioskProvisioningService>();
        sessions.Setup(x => x.GetSessionAsync("test-key", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResponse<KioskSessionDto>.Ok(new(kiosk.Id, kiosk.Code, "AREA", "Online")));
        var operatorId = Guid.NewGuid();
        var user = new Mock<ICurrentUserService>();
        user.SetupGet(x => x.IsAuthenticated).Returns(true);
        user.SetupGet(x => x.UserId).Returns(operatorId);
        var users = new Mock<IRepository<AppUser>>();
        var account = new AppUser { Id = operatorId, Role = UserRole.SystemAdministrator, IsActive = true };
        users.Setup(x => x.GetByIdAsync(operatorId, It.IsAny<CancellationToken>())).ReturnsAsync(account);
        var uow = new Mock<IUnitOfWork>();
        uow.SetupGet(x => x.Users).Returns(users.Object);
        var storage = new Mock<IStorageService>();
        using var canonical = new MemoryStream();
        KioskHdf5Reader.Sample[] samples =
        [
            new(1734300000000, "sensor", "CTRL-1", "pH", 7.5, "pH", 1, "event"),
            new(1734300000000, "edge-v2", "CTRL-1", "pH", 8, "pH", -1, "event-v2"),
            new(1734300000000, "waterbench", "station", "nh3.sample.temperature", 27, "°C", -1, "water")
        ];
        Assert.Throws<AppException>(() => KioskHdf5Reader.WriteCanonical(canonical,
            [samples[2] with { SensorCode = "NH3", Unit = "mg/L" }]));
        KioskHdf5Reader.WriteCanonical(canonical, samples);
        var fileBytes = canonical.ToArray();
        var sampleBytes = JsonSerializer.SerializeToUtf8Bytes(samples);
        storage.Setup(x => x.UploadAsync("crabsense-hdf5", It.IsAny<string>(), It.IsAny<Stream>(),
            "application/x-hdf5", It.IsAny<CancellationToken>())).ReturnsAsync("stored");
        storage.Setup(x => x.DownloadAsync("crabsense-hdf5", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream(fileBytes));
        var controller = new KioskHdf5Controller(db, storage.Object, sessions.Object, uow.Object, user.Object,
            new ConfigurationBuilder().Build())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, AppRoles.Platform)], "test"));
        Assert.IsType<OkObjectResult>(await controller.SavePolicy(kiosk.Id,
            new(true, false, false, 60, 8, 7, Guid.Empty, IncludeWaterBench: true), default));
        Assert.True((await db.KioskArchivePolicies.SingleAsync()).IncludeWaterBench);
        Assert.IsType<OkObjectResult>(await controller.RequestTestFile(kiosk.Id, default));
        controller.Request.Headers["X-Kiosk-Key"] = "test-key";
        var fileId = Guid.NewGuid();
        var checksum = Convert.ToHexString(SHA256.HashData(fileBytes));
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var file = new MemoryStream(fileBytes);
            using var metadata = new MemoryStream(sampleBytes);
            Assert.IsType<OkObjectResult>(await controller.Upload(fileId, checksum,
                new FormFile(file, 0, file.Length, "file", "test.h5"),
                new FormFile(metadata, 0, metadata.Length, "samples", "samples.json"), default));
        }

        storage.Verify(x => x.UploadAsync("crabsense-hdf5", It.IsAny<string>(), It.IsAny<Stream>(),
            "application/x-hdf5", It.IsAny<CancellationToken>()), Times.Once());
        var saved = await db.KioskHdf5Files.SingleAsync();
        Assert.Equal(kiosk.FarmingAreaId, saved.FarmingAreaId);
        var list = Assert.IsType<OkObjectResult>(await controller.List(kiosk.FarmingAreaId, kiosk.Id,
            DateTimeOffset.FromUnixTimeMilliseconds(samples[0].TimeMs), null, default));
        Assert.Contains(fileId.ToString("N"), JsonSerializer.Serialize(list.Value));
        var preview = Assert.IsType<OkObjectResult>(await controller.Preview(saved.Id, "CTRL-1", "pH", default));
        Assert.Contains("7.5", JsonSerializer.Serialize(preview.Value));
        var filtered = Assert.IsType<OkObjectResult>(await controller.Preview(saved.Id, "CTRL-1", "pH", default,
            source: "edge-v2"));
        using var result = JsonDocument.Parse(JsonSerializer.Serialize(filtered.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var data = result.RootElement.GetProperty("data");
        Assert.Equal(1, data.GetProperty("count").GetInt32());
        Assert.Equal("edge-v2", data.GetProperty("series")[0].GetProperty("source").GetString());
        var download = Assert.IsType<FileStreamResult>(await controller.Download(saved.Id, default));
        await using var received = download.FileStream;
        using var bytes = new MemoryStream();
        await received.CopyToAsync(bytes);
        Assert.Equal(fileBytes, bytes.ToArray());
        var wrongUnit = Assert.IsType<OkObjectResult>(await controller.Preview(saved.Id, "CTRL-1", "pH", default, unit: "ppm"));
        Assert.DoesNotContain("7.5", JsonSerializer.Serialize(wrongUnit.Value));
        fileBytes[0] ^= 1;
        await Assert.ThrowsAsync<InvalidDataException>(() => controller.Download(saved.Id, default));
        account.IsActive = false;
        var denied = await Assert.ThrowsAsync<AppException>(
            () => controller.RequestTestFile(kiosk.Id, default));
        Assert.Equal(403, denied.StatusCode);
    }
}
