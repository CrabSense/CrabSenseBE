using System.Linq.Expressions;
using CrabSenseBE.Application.DTOs.Reports;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Query;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

public class OperationalEfficiencyReportServiceTests
{
    [Fact]
    public async Task Report_WithCrabLotFilter_CountsOnlyCrabsFromSelectedLot()
    {
        var selectedLotId = Guid.NewGuid();
        var otherLotId = Guid.NewGuid();
        var reportDate = new DateTime(2026, 10, 15);

        var crabs = new List<Crab>
        {
            new()
            {
                Id = Guid.NewGuid(),
                CrabLotId = selectedLotId,
                Code = "CRAB-A1",
                StockedAt = reportDate,
                Status = CrabStatus.Alive
            },
            new()
            {
                Id = Guid.NewGuid(),
                CrabLotId = selectedLotId,
                Code = "CRAB-A2",
                StockedAt = reportDate,
                Status = CrabStatus.Dead
            },
            new()
            {
                Id = Guid.NewGuid(),
                CrabLotId = otherLotId,
                Code = "CRAB-B1",
                StockedAt = reportDate,
                Status = CrabStatus.Harvested
            }
        };

        var crabRepo = CreateCrabRepository(crabs);
        var crabLotRepo = new Mock<IRepository<CrabLot>>();

        crabLotRepo
            .Setup(repo => repo.AnyAsync(
                It.IsAny<Expression<Func<CrabLot, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        crabLotRepo
            .Setup(repo => repo.GetByIdAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => new CrabLot { Id = id });

        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.Crabs).Returns(crabRepo.Object);
        uow.Setup(unit => unit.CrabLots).Returns(crabLotRepo.Object);
        ConfigureKpiSources(uow);

        var service = new OperationalEfficiencyReportService(uow.Object);

        var result = await service.GetOperationalEfficiencyReportAsync(
            new OperationalEfficiencyFilterDto(
                reportDate,
                reportDate,
                selectedLotId));

        result.TotalCrabs.Should().Be(2);
        result.AliveCrabs.Should().Be(2);
        result.DeadCrabs.Should().Be(0);
        result.HarvestedCrabs.Should().Be(0);
        result.SurvivalRate.Should().Be(100m);
        result.MortalityRate.Should().Be(0m);

        crabLotRepo.Verify(repo => repo.GetByIdAsync(
            It.IsAny<Guid>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Report_WithoutCrabLotFilter_CountsCrabsFromAllLots()
    {
        var lotA = Guid.NewGuid();
        var lotB = Guid.NewGuid();
        var reportDate = new DateTime(2026, 10, 15);

        var crabs = new List<Crab>
        {
            new()
            {
                Id = Guid.NewGuid(),
                CrabLotId = lotA,
                Code = "CRAB-A1",
                StockedAt = reportDate,
                Status = CrabStatus.Alive
            },
            new()
            {
                Id = Guid.NewGuid(),
                CrabLotId = lotA,
                Code = "CRAB-A2",
                StockedAt = reportDate,
                Status = CrabStatus.Dead
            },
            new()
            {
                Id = Guid.NewGuid(),
                CrabLotId = lotB,
                Code = "CRAB-B1",
                StockedAt = reportDate,
                Status = CrabStatus.Harvested
            }
        };

        var crabRepo = CreateCrabRepository(crabs);

        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.Crabs).Returns(crabRepo.Object);
        ConfigureKpiSources(uow);

        var service = new OperationalEfficiencyReportService(uow.Object);

        var result = await service.GetOperationalEfficiencyReportAsync(
            new OperationalEfficiencyFilterDto(reportDate, reportDate));

        result.TotalCrabs.Should().Be(3);
        result.AliveCrabs.Should().Be(3);
        result.DeadCrabs.Should().Be(0);
        result.HarvestedCrabs.Should().Be(0);
        result.SurvivalRate.Should().Be(100m);
        result.MortalityRate.Should().Be(0m);
    }

    [Fact]
    public async Task EmptyCohort_ReturnsUnknownRatesAndHealth()
    {
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.Crabs).Returns(CreateCrabRepository(Array.Empty<Crab>()).Object);
        ConfigureKpiSources(uow);
        var date = new DateTime(2026, 10, 15);
        var result = await new OperationalEfficiencyReportService(uow.Object)
            .GetOperationalEfficiencyReportAsync(new(date, date));
        result.TotalCrabs.Should().Be(0);
        result.SurvivalRate.Should().BeNull();
        result.MoltingRate.Should().BeNull();
        result.HarvestRate.Should().BeNull();
        result.MortalityRate.Should().BeNull();
        result.AliveRate.Should().BeNull();
        result.HealthScore.Should().BeNull();
        result.CohortBasis.Should().Be("dashboard-kpi-event-cohort-v1");
    }

    [Fact]
    public async Task CurrentStatus_IncludesMoltedLivingCrabs_AndKeepsRealZeroRates()
    {
        var date = new DateTime(2026, 10, 15);
        var crabs = new[]
        {
            new Crab { Code = "A", StockedAt = date, Status = CrabStatus.Alive, MoltedAt = date },
            new Crab { Code = "B", StockedAt = date, Status = CrabStatus.Molting },
            new Crab { Code = "C", StockedAt = date, Status = CrabStatus.Missing, MoltedAt = date },
            new Crab { Code = "D", StockedAt = date, Status = CrabStatus.Sold, MoltedAt = date }
        };
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.Crabs).Returns(CreateCrabRepository(crabs).Object);
        ConfigureKpiSources(uow);
        var result = await new OperationalEfficiencyReportService(uow.Object)
            .GetOperationalEfficiencyReportAsync(new(date, date));
        result.TotalCrabs.Should().Be(4);
        result.MoltedCrabs.Should().Be(0);
        result.UnclassifiedCrabs.Should().Be(0);
        result.SurvivalRate.Should().Be(100m);
        result.MoltingRate.Should().Be(0m);
        result.HarvestRate.Should().Be(0m);
        result.MortalityRate.Should().Be(0m);
        result.HealthScore.Should().BeNull();
    }

    [Fact]
    public async Task Report_UsesKpiSurvivalNumeratorAndHarvestedMoltingRate()
    {
        var date = new DateTime(2026, 10, 15);
        var crabId = Guid.NewGuid();
        var crab = new Crab
        {
            Id = crabId,
            Code = "HARVESTED-AFTER-MOLT",
            StockedAt = date,
            Status = CrabStatus.Harvested
        };
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.Crabs)
            .Returns(CreateCrabRepository(new[] { crab }).Object);
        ConfigureKpiSources(uow);

        var harvestedAt = date.AddHours(12);
        var harvestRepo = new Mock<IRepository<CrabHarvestHistory>>();
        harvestRepo.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CrabHarvestHistory>
            {
                new() { CrabId = crabId, HarvestedAt = harvestedAt, WeightGram = 220m }
            });
        uow.Setup(unit => unit.CrabHarvestHistories).Returns(harvestRepo.Object);

        var moltRepo = new Mock<IRepository<MoltingRecord>>();
        moltRepo.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<MoltingRecord>
            {
                new()
                {
                    CrabId = crabId,
                    Result = "success",
                    CompletedAt = date.AddHours(10),
                    IsVoided = false
                }
            });
        uow.Setup(unit => unit.MoltingRecords).Returns(moltRepo.Object);

        var result = await new OperationalEfficiencyReportService(uow.Object)
            .GetOperationalEfficiencyReportAsync(new(date, date));

        result.SurvivalCrabs.Should().Be(1);
        result.SurvivalRate.Should().Be(100m);
        result.TotalHarvestWeightKg.Should().Be(0.22m);
        result.MoltingAmongHarvestedRate.Should().Be(100m);
    }

    private static Mock<IRepository<Crab>> CreateCrabRepository(
        IEnumerable<Crab> crabs)
    {
        var repo = new Mock<IRepository<Crab>>();

        repo.Setup(repository => repository.Query())
            .Returns(new TestAsyncEnumerable<Crab>(crabs));
        repo.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(crabs.ToList());

        return repo;
    }

    private static void ConfigureKpiSources(Mock<IUnitOfWork> uow)
    {
        var statusRepo = new Mock<IRepository<CrabStatusHistory>>();
        statusRepo.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CrabStatusHistory>());
        uow.Setup(unit => unit.CrabStatusHistories).Returns(statusRepo.Object);

        var deathRepo = new Mock<IRepository<CrabMortalityRecord>>();
        deathRepo.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CrabMortalityRecord>());
        uow.Setup(unit => unit.CrabMortalityRecords).Returns(deathRepo.Object);

        var harvestRepo = new Mock<IRepository<CrabHarvestHistory>>();
        harvestRepo.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CrabHarvestHistory>());
        uow.Setup(unit => unit.CrabHarvestHistories).Returns(harvestRepo.Object);

        var moltRepo = new Mock<IRepository<MoltingRecord>>();
        moltRepo.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<MoltingRecord>());
        uow.Setup(unit => unit.MoltingRecords).Returns(moltRepo.Object);
    }

   private sealed class TestAsyncEnumerable<T> :
    EnumerableQuery<T>, IAsyncEnumerable<T>, IQueryable<T>
{
    public TestAsyncEnumerable(IEnumerable<T> enumerable)
        : base(enumerable)
    {
    }

    public TestAsyncEnumerable(Expression expression)
        : base(expression)
    {
    }

    IAsyncEnumerator<T> IAsyncEnumerable<T>.GetAsyncEnumerator(
        CancellationToken cancellationToken)
    {
        return new TestAsyncEnumerator<T>(
            ((IEnumerable<T>)this).GetEnumerator());
    }

    IQueryProvider IQueryable.Provider =>
        new TestAsyncQueryProvider<T>(this);
}

private sealed class TestAsyncEnumerator<T>(
    IEnumerator<T> innerEnumerator) : IAsyncEnumerator<T>
{
    public T Current => innerEnumerator.Current;

    public ValueTask<bool> MoveNextAsync() =>
        new(innerEnumerator.MoveNext());

    public ValueTask DisposeAsync()
    {
        innerEnumerator.Dispose();
        return ValueTask.CompletedTask;
    }
}

private sealed class TestAsyncQueryProvider<TEntity>(
    IQueryProvider innerProvider) : IAsyncQueryProvider
{
    public IQueryable CreateQuery(Expression expression)
    {
        var elementType = expression.Type.GetGenericArguments()[0];

        return (IQueryable)Activator.CreateInstance(
            typeof(TestAsyncEnumerable<>).MakeGenericType(elementType),
            expression)!;
    }

    public IQueryable<TElement> CreateQuery<TElement>(
        Expression expression)
    {
        return new TestAsyncEnumerable<TElement>(expression);
    }

    public object? Execute(Expression expression) =>
        innerProvider.Execute(expression);

    public TResult Execute<TResult>(Expression expression) =>
        innerProvider.Execute<TResult>(expression);

    public TResult ExecuteAsync<TResult>(
        Expression expression,
        CancellationToken cancellationToken = default)
    {
        var resultType = typeof(TResult).GetGenericArguments()[0];

        var executeMethod = typeof(IQueryProvider)
            .GetMethods()
            .Single(method =>
                method.Name == nameof(IQueryProvider.Execute)
                && method.IsGenericMethod)
            .MakeGenericMethod(resultType);

        var executionResult = executeMethod.Invoke(
            innerProvider,
            new object[] { expression });

        var task = typeof(Task)
            .GetMethod(nameof(Task.FromResult))!
            .MakeGenericMethod(resultType)
            .Invoke(null, new[] { executionResult });

        return (TResult)task!;
    }
}
}