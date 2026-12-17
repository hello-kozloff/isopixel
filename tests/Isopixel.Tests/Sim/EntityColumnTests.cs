using Isopixel.Sim;

namespace Isopixel.Tests.Sim;

/// <summary>Columns registered by modules and games on the entity store (E1 phase 4, ADR 0010).</summary>
public sealed class EntityColumnTests
{
    [Fact]
    public void ColumnsHaveTheCapacityAndAreZeroedOnCreateAndOnSlotReuse()
    {
        var store = new EntityStore(4);
        var heat = store.AddColumn<float>("test.heat");
        var owner = store.AddColumn<long>("test.owner");
        Assert.Equal(4, heat.Length);
        Assert.Equal(["test.heat", "test.owner"], store.ColumnNames.ToArray());

        var a = store.Create(1, 0, 0, 0);
        Assert.Equal(0f, heat[a.Index]);
        heat[a.Index] = 9f;
        owner[a.Index] = 42;
        store.Destroy(a);
        var b = store.Create(1, 0, 0, 0);
        Assert.Equal(a.Index, b.Index); // the freed slot is reused
        Assert.Equal(0f, heat[b.Index]);
        Assert.Equal(0, owner[b.Index]);
    }

    [Fact]
    public void RegisteringAfterTheFirstCreateOrTwiceThrows()
    {
        var store = new EntityStore(2);
        store.AddColumn<int>("test.a");
        Assert.Throws<InvalidOperationException>(() => store.AddColumn<byte>("test.a"));
        store.Create(1, 0, 0, 0);
        Assert.Throws<InvalidOperationException>(() => store.AddColumn<int>("test.b"));
    }

    [Fact]
    public void ManyColumnsGrowTheTable()
    {
        var store = new EntityStore(2);
        var columns = new int[9][];
        for (var i = 0; i < columns.Length; i++)
            columns[i] = store.AddColumn<int>($"test.c{i}");
        for (var i = 0; i < columns.Length; i++)
            columns[i][0] = i + 1;
        store.Create(1, 0, 0, 0);
        for (var i = 0; i < columns.Length; i++)
            Assert.Equal(0, columns[i][0]);
    }

    [Fact]
    public void CreateAndDestroyWithColumnsDoNotAllocate()
    {
        var store = new EntityStore(64);
        store.AddColumn<ushort>("test.item");
        store.AddColumn<int>("test.amount");
        store.AddColumn<long>("test.think");
        var ids = new Isopixel.Core.EntityId[64];
        Assert.Equal(0, Allocations.Fewest(() =>
        {
            for (var i = 0; i < ids.Length; i++)
                ids[i] = store.Create(1, i, i, 0);
            for (var i = 0; i < ids.Length; i++)
                store.Destroy(ids[i]);
        }));
    }
}
