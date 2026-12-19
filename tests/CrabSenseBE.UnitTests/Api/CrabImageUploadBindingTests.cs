using System.Net;
using System.Net.Http.Headers;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Media;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace CrabSenseBE.UnitTests.Api;

public sealed class CrabImageUploadBindingTests
{
    [Fact]
    public async Task MultipartFiles_BindsUploadedImage()
    {
        var images = new Mock<ICrabImageService>();
        images.Setup(s => s.UploadAsync(It.IsAny<IReadOnlyList<CrabImageFile>>(),
                null, null, It.IsAny<Guid?>(), It.IsAny<CancellationToken>(), false, false))
            .Returns((IReadOnlyList<CrabImageFile> files, Guid? _, Guid? __, Guid? ___,
                CancellationToken ____, bool _____, bool ______) =>
            {
                Assert.Single(files);
                Assert.Equal("image/png", files[0].ContentType);
                return Task.FromResult(ApiResponse<IReadOnlyList<CrabImageDto>>.Ok(
                    Array.Empty<CrabImageDto>()));
            });
        await using var api = PermissionApiFactory.Create(services =>
        {
            services.AddSingleton(Mock.Of<IFarmingService>());
            services.AddSingleton(images.Object);
        });
        using var form = new MultipartFormDataContent();
        using var file = new ByteArrayContent(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "files", "crab.png");
        using var response = await api.SendAsync(UserRole.FarmStaff.ToString(), Guid.NewGuid(),
            HttpMethod.Post, "/api/crabs/images", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        images.Verify(s => s.UploadAsync(It.IsAny<IReadOnlyList<CrabImageFile>>(),
            null, null, It.IsAny<Guid?>(), It.IsAny<CancellationToken>(), false, false), Times.Once);
    }
}
