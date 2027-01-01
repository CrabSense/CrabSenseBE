using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Security.Claims;

namespace CrabSenseBE.UnitTests.Infrastructure;
public sealed class SensorManagementTests
{
    private static AppDbContext Db()=>new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static SensorManagementController Controller(AppDbContext db)=>new(db)
    {
        ControllerContext=new ControllerContext{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity(
            new[]{new Claim(ClaimTypes.NameIdentifier,Guid.NewGuid().ToString())},"test"))}}
    };
    [Fact]
    public async Task Ras_ingest_uses_only_its_own_float_and_registers_its_meter_without_manual_database_edits()
    {
        await using var db = Db();
        var area = new FarmingArea { Code = "RAS-AREA", Name = "RAS area" };
        var other = new Device { DeviceCode = "CrabSense-C115", DeviceType = "esp32" };
        var controller = new Device
        {
            DeviceCode = "CTRL-303E2E3A-36F3-477A-BBF8-139677B2B8FE",
            DeviceType = "esp32-ras", FarmingAreaId = area.Id
        };
        var foreignFloat = new Sensor
        {
            DeviceId = other.Id, SensorCode = "float_1", SensorType = "Float", Unit = "state"
        };
        var transferredFloat = new Sensor
        {
            DeviceId = controller.Id, FarmingAreaId = area.Id,
            SensorCode = "CrabSense-A518_float_1", SensorType = "Float", Unit = "state"
        };
        db.FarmingAreas.Add(area);
        db.Devices.AddRange(other, controller);
        db.Sensors.AddRange(foreignFloat, transferredFloat);
        await db.SaveChangesAsync();

        var service = new IotService(new UnitOfWork(db), Mock.Of<IStorageService>(),
            Mock.Of<IAlertService>(), Mock.Of<IRasFlowService>(), NullLogger<IotService>.Instance);
        await service.IngestSensorDataBatchAsync(new SensorDataBatchRequest([
            new SensorDataRequest(controller.DeviceCode, controller.DeviceCode + "_float_1", 1, "state", default),
            new SensorDataRequest(controller.DeviceCode, controller.DeviceCode + "_meter_v", 231.7m, "V", default)
        ]), controller.Id, controller.DeviceCode);

        Assert.Equal(2, await db.WaterMeasurements.CountAsync());
        Assert.Contains(await db.WaterMeasurements.ToListAsync(), reading => reading.SensorId == transferredFloat.Id);
        Assert.DoesNotContain(await db.WaterMeasurements.ToListAsync(), reading => reading.SensorId == foreignFloat.Id);
        var meter = await db.Sensors.SingleAsync(sensor => sensor.SensorCode == controller.DeviceCode + "_meter_v");
        Assert.Equal(controller.Id, meter.DeviceId);
        Assert.Equal("V", meter.Unit);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => service.IngestSensorDataAsync(
            new SensorDataRequest(controller.DeviceCode, "float_1", 1, "state", default),
            controller.Id, controller.DeviceCode))).StatusCode);

        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => service.IngestSensorDataBatchAsync(
            new SensorDataBatchRequest([
                new SensorDataRequest(controller.DeviceCode, controller.DeviceCode + "_meter_a", 1.2m, "A", default),
                new SensorDataRequest(controller.DeviceCode, "float_1", 1, "state", default)
            ]), controller.Id, controller.DeviceCode))).StatusCode);
        Assert.False(await db.Sensors.AnyAsync(sensor => sensor.SensorCode == controller.DeviceCode + "_meter_a"));
    }
    [Fact]
    public async Task Disabled_or_missing_port_cannot_ingest_and_backfill_does_not_drive_automation()
    {
        await using var db=Db();
        var d=new Device{DeviceCode="CrabSense-SIM1",CapabilityVersion=1,Status=DeviceStatus.Offline,IpAddress="192.168.137.224"};
        var p=new ControllerPort{DeviceId=d.Id,PortCode="P1",PortType="ANALOG_INPUT",Gpio=34,ConfigVersion=1,IsPresent=true,SensorCode="ph"};
        var s=new Sensor{DeviceId=d.Id,ControllerPortId=p.Id,SensorCode="ph",SensorType="pH",Unit="pH",IsActive=false};
        db.Devices.Add(d);db.ControllerPorts.Add(p);db.Sensors.Add(s);await db.SaveChangesAsync();
        var flow=new Mock<IRasFlowService>();var alerts=new Mock<IAlertService>();
        var service=new IotService(new UnitOfWork(db),Mock.Of<IStorageService>(),alerts.Object,flow.Object,NullLogger<IotService>.Instance);
        var req=new SensorDataRequest(d.DeviceCode,s.SensorCode,7m,"pH",DateTime.UtcNow);
        Assert.Equal(409,(await Assert.ThrowsAsync<AppException>(()=>service.IngestSensorDataAsync(req,d.Id,d.DeviceCode))).StatusCode);
        s.IsActive=true;p.IsPresent=false;await db.SaveChangesAsync();
        Assert.Equal(409,(await Assert.ThrowsAsync<AppException>(()=>service.IngestSensorDataAsync(req,d.Id,d.DeviceCode))).StatusCode);
        p.IsPresent=true;await db.SaveChangesAsync();
        Assert.Equal(400,(await Assert.ThrowsAsync<AppException>(()=>service.IngestSensorDataAsync(req with {Unit="mg/L"},d.Id,d.DeviceCode))).StatusCode);
        await service.IngestSensorDataAsync(req with{MeasuredAt=DateTime.UtcNow.AddHours(-2),IpAddress="192.168.137.225"},d.Id,d.DeviceCode);
        Assert.Equal("Backfill",(await db.WaterMeasurements.SingleAsync()).DataQuality);
        Assert.Null(s.LastSeenAt);
        Assert.Null(d.LastSeenAt);
        Assert.Equal(DeviceStatus.Offline,d.Status);
        Assert.Equal("192.168.137.224",d.IpAddress);
        flow.Verify(x=>x.ApplyAutoRelaysAsync(It.IsAny<Guid>(),It.IsAny<CancellationToken>()),Times.Never);
        await service.IngestSensorDataAsync(req with {MeasuredAt=DateTime.UtcNow},d.Id,d.DeviceCode);
        Assert.NotNull(d.LastSeenAt);
        Assert.Equal(DeviceStatus.Online,d.Status);
    }
    [Fact]
    public async Task Register_port_and_configuration_with_manual_calibration_are_persisted()
    {
        await using var db=Db();
        var d=new Device{DeviceCode="esp",CapabilityVersion=1};
        var p=new ControllerPort{DeviceId=d.Id,PortCode="ADC",PortType="ANALOG_INPUT",Gpio=34,ConfigVersion=1,IsPresent=true,SensorCode="ph"};
        db.Devices.Add(d);db.ControllerPorts.Add(p);await db.SaveChangesAsync();
        var api=Controller(db);
        await api.Register(new RegisterSensorFromPort(d.Id,p.Id,"ph","pH","pH"),default);
        var s=await db.Sensors.SingleAsync();
        Assert.Equal(p.Id,s.ControllerPortId);
        await api.Configuration(s.Id,new SensorConfigurationRequest(10,60,s.ConfigurationVersion),default);
        Assert.Equal(10,s.SamplingIntervalSeconds);Assert.Null(s.AppliedConfigurationVersion);
        await api.Calibration(s.Id,new SensorCalibrationRequest(DateTimeOffset.UtcNow,7,7.1m,"pH","buffer","Passed"),default);
        Assert.Single(await db.SensorCalibrations.ToListAsync());
        Assert.Contains(await db.OperationLogs.ToListAsync(),x=>x.Action=="RecordSensorCalibration");
        await api.Disable(s.Id,default);Assert.False(s.IsActive);Assert.Null(s.LastSeenAt);
        await api.Enable(s.Id,default);Assert.True(s.IsActive);Assert.Null(s.LastSeenAt);
    }
    [Fact]
    public async Task Bus_register_must_be_unique_and_output_is_not_sensor_input()
    {
        await using var db=Db();
        var d=new Device{DeviceCode="esp",CapabilityVersion=1};
        var bus=new ControllerPort{DeviceId=d.Id,PortCode="BUS",PortType="RS485",Gpio=16,SecondaryGpio=17,ConfigVersion=1,IsPresent=true};
        var output=new ControllerPort{DeviceId=d.Id,PortCode="OUT",PortType="DIGITAL_OUTPUT",Gpio=19,ConfigVersion=1,IsPresent=true};
        db.Devices.Add(d);db.ControllerPorts.AddRange(bus,output);await db.SaveChangesAsync();
        var api=Controller(db);
        await api.Register(new RegisterSensorFromPort(d.Id,bus.Id,"ph","pH","pH",BusAddress:"1",BusRegister:"40001"),default);
        await api.Register(new RegisterSensorFromPort(d.Id,bus.Id,"temp","Temperature","C",BusAddress:"1",BusRegister:"40002"),default);
        Assert.Equal(409,(await Assert.ThrowsAsync<AppException>(()=>api.Register(new RegisterSensorFromPort(d.Id,bus.Id,"duplicate","pH","pH",BusAddress:"1",BusRegister:"40001"),default))).StatusCode);
        Assert.Equal(409,(await Assert.ThrowsAsync<AppException>(()=>api.Register(new RegisterSensorFromPort(d.Id,output.Id,"bad","pH","pH"),default))).StatusCode);
        Assert.Equal(2,await db.Sensors.CountAsync());
    }
}
