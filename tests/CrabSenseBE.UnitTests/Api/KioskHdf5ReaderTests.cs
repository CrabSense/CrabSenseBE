using System.IO.Compression;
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
            new(1734300060000, "ups", "UPS-1", "battery", 98.5, "%", 2, "event-2"),
            new(1734300060000, "rail", "rail-1", "rail.position.x", 125.5, "mm", -1, "event-3"),
            new(1734300060000, "relay", "relay-1", "relay.1", 1, "state", 1, "event-4"),
            new(1734300060000, "waterbench-diagnostic", "bench-1", "diagnostic.ph_pin_mv", 1450, "mV", -1, "event-5")
        ];
        using var first = new MemoryStream();
        using var second = new MemoryStream();
        KioskHdf5Reader.WriteCanonical(first, samples);
        KioskHdf5Reader.WriteCanonical(second, samples);
        Assert.Equal(first.ToArray(), second.ToArray());

        using var read = new MemoryStream(first.ToArray());
        var rows = KioskHdf5Reader.Read(read, out var structure);
        Assert.Equal(samples.Length, rows.Count);
        Assert.Equal("Nhiệt độ", rows[0].SensorCode);
        Assert.Equal("°C", rows[0].Unit);
        Assert.Equal(98.5, rows[1].Value);
        Assert.Equal(1734300060000, rows[1].MeasuredAt.ToUnixTimeMilliseconds());
        Assert.Equal(samples.Select(x => x.Source), rows.Select(x => x.Source));
        Assert.All(rows, row => Assert.Null(row.Detail));
        Assert.DoesNotContain(structure.Single(group => group.Path == "/measurements").Fields, field => field.Name == "detail");
        Assert.Equal(new[] { "sensor", "ups", "rail", "relay", "waterbench-diagnostic" },
            KioskHdf5Reader.Sources(KioskHdf5Reader.SourceMask(rows.Select(x => x.Source))));
    }

    [Fact]
    public void Controller_detail_round_trips_with_numeric_samples_in_the_same_archive()
    {
        KioskHdf5Reader.Sample[] samples =
        [
            new(1734300000000, "rail", "RailCam-1", "rail.board_fault", 1, "state", -1, "event-1", "Lỗi hành trình"),
            new(1734300000000, "relay", "Relay-1", "relay.1", 1, "state", 1, "event-2")
        ];
        using var stream = new MemoryStream();
        KioskHdf5Reader.WriteCanonical(stream, samples);
        stream.Position = 0;
        var rows = KioskHdf5Reader.Read(stream, out var structure);
        Assert.Equal("Lỗi hành trình", rows[0].Detail);
        Assert.Null(rows[1].Detail);
        var detail = Assert.Single(structure.Single(group => group.Path == "/measurements").Fields,
            field => field.Name == "detail");
        Assert.Equal("UTF-8", detail.Encoding);
        Assert.Equal((ulong)samples.Length, detail.Dimensions[0]);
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
            new(1734300000000, "waterbench", "station", "nh3.sample.temperature", 27, "°C", -1, "water"),
            new(1734300000000, "rail", "RailCam-1", "rail.command.result", 1, "text", -1, "command", "rejected")
        ];
        Assert.Throws<AppException>(() => KioskHdf5Reader.WriteCanonical(canonical,
            [samples[2] with { SensorCode = "NH3", Unit = "mg/L" }]));
        KioskHdf5Reader.WriteCanonical(canonical, samples);
        var fileBytes = canonical.ToArray();
        var sampleBytes = JsonSerializer.SerializeToUtf8Bytes(samples);
        byte[]? written = null;
        var storageUnavailable = false;
        storage.Setup(x => x.UploadAsync("crabsense-hdf5", It.IsAny<string>(), It.IsAny<Stream>(),
            "application/x-hdf5", It.IsAny<CancellationToken>()))
            .Callback<string, string, Stream, string, CancellationToken>((_, _, stream, _, _) =>
            {
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                written = copy.ToArray();
            }).ReturnsAsync(() => storageUnavailable ? throw new IOException("MinIO unavailable") : "stored");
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
        var policy = await db.KioskArchivePolicies.SingleAsync();
        var stale = await Assert.ThrowsAsync<AppException>(() => controller.ReportApplyFailure(
            new(Guid.NewGuid(), "archive-directory"), default));
        Assert.Equal(409, stale.StatusCode);
        Assert.IsType<OkObjectResult>(await controller.ReportApplyFailure(
            new(policy.Version, "archive-directory"), default));
        Assert.Equal(policy.Version, policy.FailedVersion);
        Assert.NotNull(policy.LastApplyErrorAt);
        Assert.IsType<OkObjectResult>(await controller.Applied(new(policy.Version, 0, 0, null, null, null), default));
        Assert.Null(policy.FailedVersion);
        Assert.Equal(policy.Version, policy.AppliedVersion);
        Assert.NotNull(policy.LastApplyError);
        var fileId = Guid.NewGuid();
        var checksum = Convert.ToHexString(SHA256.HashData(fileBytes));

        async Task<IActionResult> SendCompressedAsync(byte[] body, string sha)
        {
            using var stream = new MemoryStream(body);
            controller.Request.Body = stream;
            controller.Request.ContentLength = stream.Length;
            return await controller.UploadCompressed(fileId, sha, default);
        }

        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() =>
            SendCompressedAsync(sampleBytes, checksum))).StatusCode);
        Assert.Equal(413, (await Assert.ThrowsAsync<AppException>(() =>
            SendCompressedAsync(Compress(new byte[12 * 1024 * 1024 + 1]), checksum))).StatusCode);
        var compressed = Compress(sampleBytes);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() =>
            SendCompressedAsync(compressed, new string('0', 64)))).StatusCode);
        storageUnavailable = true;
        await Assert.ThrowsAsync<IOException>(() => SendCompressedAsync(compressed, checksum));
        Assert.Empty(await db.KioskHdf5Files.ToListAsync());
        storageUnavailable = false;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var receipt = Assert.IsType<OkObjectResult>(await SendCompressedAsync(compressed, checksum));
            Assert.Contains(checksum.ToLowerInvariant(), JsonSerializer.Serialize(receipt.Value));
        }
        Assert.Equal(fileBytes, written);
        var adjusted = samples.Select(sample => sample with { Value = sample.Value + 1 }).ToArray();
        using var other = new MemoryStream();
        KioskHdf5Reader.WriteCanonical(other, adjusted);
        var otherHash = Convert.ToHexString(SHA256.HashData(other.ToArray()));
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() =>
            SendCompressedAsync(Compress(JsonSerializer.SerializeToUtf8Bytes(adjusted)), otherHash))).StatusCode);

        using var file = new MemoryStream(fileBytes);
        using var metadata = new MemoryStream(sampleBytes);
        Assert.IsType<OkObjectResult>(await controller.Upload(fileId, checksum,
            new FormFile(file, 0, file.Length, "file", "test.h5"),
            new FormFile(metadata, 0, metadata.Length, "samples", "samples.json"), default));

        storage.Verify(x => x.UploadAsync("crabsense-hdf5", It.IsAny<string>(), It.IsAny<Stream>(),
            "application/x-hdf5", It.IsAny<CancellationToken>()), Times.Exactly(2));
        var saved = await db.KioskHdf5Files.SingleAsync();
        Assert.Equal(kiosk.FarmingAreaId, saved.FarmingAreaId);
        var list = Assert.IsType<OkObjectResult>(await controller.List(kiosk.FarmingAreaId, kiosk.Id,
            DateTimeOffset.FromUnixTimeMilliseconds(samples[0].TimeMs), null, default, source: "waterbench",
            receivedFrom: new DateTimeOffset(saved.CreatedAt.AddSeconds(-1), TimeSpan.Zero)));
        Assert.Contains(fileId.ToString("N"), JsonSerializer.Serialize(list.Value));
        var excluded = Assert.IsType<OkObjectResult>(await controller.List(kiosk.FarmingAreaId, kiosk.Id,
            null, null, default, source: "ups"));
        Assert.DoesNotContain(fileId.ToString("N"), JsonSerializer.Serialize(excluded.Value));
        var preview = Assert.IsType<OkObjectResult>(await controller.Preview(saved.Id, "CTRL-1", "pH", default));
        Assert.Contains("7.5", JsonSerializer.Serialize(preview.Value));
        var filtered = Assert.IsType<OkObjectResult>(await controller.Preview(saved.Id, "CTRL-1", "pH", default,
            source: "edge-v2", from: DateTimeOffset.FromUnixTimeMilliseconds(samples[1].TimeMs),
            column: "value", match: "8"));
        using var result = JsonDocument.Parse(JsonSerializer.Serialize(filtered.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var data = result.RootElement.GetProperty("data");
        Assert.Equal(1, data.GetProperty("count").GetInt32());
        Assert.Equal("edge-v2", data.GetProperty("series")[0].GetProperty("source").GetString());
        Assert.Equal("/measurements", data.GetProperty("structure")[1].GetProperty("path").GetString());
        Assert.Equal("Int64", data.GetProperty("structure")[1].GetProperty("fields")[0].GetProperty("type").GetString());
        var railPreview = Assert.IsType<OkObjectResult>(await controller.Preview(saved.Id, null, null, default,
            column: "detail", match: "REJECT"));
        using var railResult = JsonDocument.Parse(JsonSerializer.Serialize(railPreview.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var railData = railResult.RootElement.GetProperty("data");
        Assert.Equal(1, railData.GetProperty("count").GetInt32());
        Assert.Equal("rejected", railData.GetProperty("rows")[0].GetProperty("detail").GetString());
        Assert.Equal(0, railData.GetProperty("series").GetArrayLength());
        var download = Assert.IsType<FileStreamResult>(await controller.Download(saved.Id, default));
        await using var received = download.FileStream;
        using var bytes = new MemoryStream();
        await received.CopyToAsync(bytes);
        Assert.Equal(fileBytes, bytes.ToArray());

        saved.DriveStorageKey = "private-backup";
        saved.BackedUpAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        var drive = new Mock<IMediaStorageService>();
        drive.SetupGet(x => x.ProviderName).Returns("GoogleDrive");
        drive.Setup(x => x.EnsurePrivateAccessAsync("private-backup", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var corrupt = fileBytes.ToArray();
        corrupt[^1] ^= 1;
        drive.Setup(x => x.DownloadAsync("private-backup", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream(corrupt));
        var mismatch = await Assert.ThrowsAsync<AppException>(() => controller.RestoreBackup(saved.Id, drive.Object, default));
        Assert.Equal(409, mismatch.StatusCode);
        storage.Verify(x => x.UploadAsync("crabsense-hdf5", It.IsAny<string>(), It.IsAny<Stream>(),
            "application/x-hdf5", It.IsAny<CancellationToken>()), Times.Exactly(2));
        drive.Setup(x => x.DownloadAsync("private-backup", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream(fileBytes));
        Assert.IsType<OkObjectResult>(await controller.RestoreBackup(saved.Id, drive.Object, default));
        storage.Verify(x => x.UploadAsync("crabsense-hdf5", saved.ObjectName, It.IsAny<Stream>(),
            "application/x-hdf5", It.IsAny<CancellationToken>()), Times.Exactly(3));

        var wrongUnit = Assert.IsType<OkObjectResult>(await controller.Preview(saved.Id, "CTRL-1", "pH", default, unit: "ppm"));
        using var wrongUnitResult = JsonDocument.Parse(JsonSerializer.Serialize(wrongUnit.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(0, wrongUnitResult.RootElement.GetProperty("data").GetProperty("count").GetInt32());
        fileBytes[0] ^= 1;
        await Assert.ThrowsAsync<InvalidDataException>(() => controller.Download(saved.Id, default));
        account.IsActive = false;
        var denied = await Assert.ThrowsAsync<AppException>(
            () => controller.RequestTestFile(kiosk.Id, default));
        Assert.Equal(403, denied.StatusCode);
        Assert.Equal(401, (await Assert.ThrowsAsync<AppException>(
            () => controller.RestoreBackup(saved.Id, drive.Object, default))).StatusCode);
        storage.Verify(x => x.UploadAsync("crabsense-hdf5", saved.ObjectName, It.IsAny<Stream>(),
            "application/x-hdf5", It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    private static byte[] Compress(byte[] data)
    {
        using var result = new MemoryStream();
        using (var gzip = new GZipStream(result, CompressionLevel.Fastest, leaveOpen: true))
            gzip.Write(data);
        return result.ToArray();
    }
}
