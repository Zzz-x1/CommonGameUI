using System.ComponentModel;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed class IndexedNotificationTests
{
    [ViewModel]
    public class BaseVm
    {
        private int _value;
        internal Exception? Fault;

        [FieldNotify]
        public int Value
        {
            get => _value;
            set
            {
                _value = value;
                if (Fault != null) throw Fault;
            }
        }
    }

    [ViewModel]
    public sealed class DerivedVm : BaseVm
    {
        [FieldNotify] public int Other { get; set; }
        [FieldNotify(nameof(Value))] public bool Enabled => Value > 0;
        [Command(CanExecute = nameof(Enabled))]
        public void Buy()
        {
        }
    }

    [ViewModel]
    public class PriceVm
    {
        [FieldNotify] public int Price { get; set; }
        [FieldNotify(nameof(Price))] public virtual int Total => Price;
    }

    [ViewModel]
    public sealed class OrderVm : PriceVm
    {
        [FieldNotify] public int Quantity { get; set; }
        [FieldNotify(nameof(Price), nameof(Quantity))] public override int Total => Price * Quantity;
    }

    [Fact]
    public async Task ReadOnlyOverrideUsesConcreteDependenciesWithoutChangingBaseDispatch()
    {
        await using var runtime = new MvvmRuntime();
        var order = new OrderVm { Quantity = 2 };
        var single = new PriceVm();
        var totals = new List<int>();
        var first = runtime.Subscribe((IMvvmObject)(object)order, "Total", () => totals.Add(order.Total));
        var second = runtime.Subscribe((IMvvmObject)(object)single, "Total", () => totals.Add(single.Total));
        order.Price = 3;
        single.Price = 7;
        order.Quantity = 4;
        Assert.Equal(new[] { 6, 7, 12 }, totals);
        runtime.Unsubscribe(first);
        runtime.Unsubscribe(second);
    }

    [Fact]
    public void MutatingSetterKeepsOriginalFailureAndStillNotifiesDependents()
    {
        var vm = new DerivedVm { Fault = new ArgumentException() };
        var observer = new InvalidOperationException();
        var model = (IMvvmObject)(object)vm;
        var names = new List<string?>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == "Value") throw observer;
        };
        model.PropertyChanged += (_, e) => names.Add(e.PropertyName);
        Assert.Same(vm.Fault, Assert.Throws<ArgumentException>(() => vm.Value = 2));
        Assert.Equal(new[] { "Value", "Enabled" }, names);
        Assert.Same(observer, Assert.Single(UIFailure.GetSecondaryExceptions(vm.Fault)));
        Assert.Same(vm.Fault, Assert.Throws<ArgumentException>(() => vm.Value = 2));
        Assert.Equal(2, names.Count);
    }

    [Fact]
    public async Task OnlyTheChangedMemberAndItsDependentsVisitEdges()
    {
        await using var runtime = new MvvmRuntime();
        var vm = new DerivedVm();
        var model = (IMvvmObject)(object)vm;
        var hits = 0;
        var unrelated = 0;
        var other = runtime.Subscribe(model, "Other", () => unrelated++);
        var busy = runtime.Subscribe(model, "Buy", () => unrelated++);
        var source = runtime.Subscribe(model, "Value", () => hits++);
        var condition = runtime.Plans.Member(model, "Buy", MvvmMemberKind.Command).CanExecute!;
        Assert.Equal("Enabled", condition);
        var enabled = runtime.Subscribe(model, condition, () => hits++);
        var field = typeof(BaseVm).GetField("__mvvmChanged",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Assert.Single(((Delegate)field.GetValue(vm)!).GetInvocationList());
        vm.Value = 1;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 2; i < 502; i++)
            vm.Value = i;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(1002, hits);
        Assert.Equal(0, unrelated);
        Assert.Equal(0, allocated);
        runtime.NotifyCommand(model, "Buy");
        vm.Other++;
        Assert.Equal(2, unrelated);
        Assert.Equal(1002, hits);
        runtime.Unsubscribe(other);
        runtime.Unsubscribe(source);
        runtime.Unsubscribe(enabled);
        runtime.Unsubscribe(busy);
        Assert.Null(field.GetValue(vm));
        Assert.Equal(0, runtime.SubscriptionCount);
    }

    [Fact]
    public async Task ReentrantRemovalAndReuseCannotDeliverAnOldChangeToANewEdge()
    {
        await using var runtime = new MvvmRuntime();
        var vm = new DerivedVm();
        var model = (IMvvmObject)(object)vm;
        var hits = 0;
        var stale = runtime.Subscribe(model, "Other", () => Assert.Fail("retired edge"));
        var middle = runtime.Subscribe(model, "Other", () => hits++);
        var next = 0;
        var first = runtime.Subscribe(model, "Other", () =>
        {
            if (next != 0) return;
            runtime.Unsubscribe(stale);
            next = runtime.Subscribe(model, "Other", () => hits += 10);
            vm.Other++;
        });
        vm.Other++;
        Assert.Equal(stale, next);
        Assert.Equal(12, hits);
        runtime.Unsubscribe(first);
        vm.Other++;
        Assert.Equal(23, hits);
        runtime.Unsubscribe(middle);
        runtime.Unsubscribe(next);
    }

    [Fact]
    public async Task ReturningToTheSameModelDuringAnEventCannotDeliverTheOldSnapshot()
    {
        await using var runtime = new MvvmRuntime();
        await using var other = new MvvmRuntime();
        var first = new DerivedVm();
        var second = new DerivedVm();
        var a = (IMvvmObject)(object)first;
        var b = (IMvvmObject)(object)second;
        int current = 0, delivered = 0, external = 0, independent = 0;
        void Replace(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName != nameof(first.Other)) return;
            external++;
            runtime.Unsubscribe(current);
            var temporary = runtime.Subscribe(b, nameof(second.Other), () => Assert.Fail("detached model"));
            runtime.Unsubscribe(temporary);
            current = runtime.Subscribe(a, nameof(first.Other), () => delivered++);
        }

        a.PropertyChanged += Replace;
        var observer = other.Subscribe(a, nameof(first.Other), () => independent++);
        current = runtime.Subscribe(a, nameof(first.Other), () => Assert.Fail("stale subscription"));
        first.Other++;
        Assert.Equal((1, 1, 0), (external, independent, delivered));
        a.PropertyChanged -= Replace;
        second.Other++;
        first.Other++;
        Assert.Equal((1, 2, 1), (external, independent, delivered));
        other.Unsubscribe(observer);
        first.Other++;
        Assert.Equal((1, 2, 2), (external, independent, delivered));
        runtime.Unsubscribe(current);
    }

    [Fact]
    public async Task ReusingTheOnlyGeneratedListenerDoesNotAllocateAfterWarmup()
    {
        await using var runtime = new MvvmRuntime();
        var first = (IMvvmObject)(object)new DerivedVm();
        var second = (IMvvmObject)(object)new DerivedVm();
        int hits = 0;
        Action changed = () => hits++;
        void Observe(IMvvmObject model)
        {
            int edge = runtime.Subscribe(model, nameof(DerivedVm.Other), changed);
            model.NotifyChanged(nameof(DerivedVm.Other));
            runtime.Unsubscribe(edge);
        }
        Observe(first);
        Observe(second);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++)
            Observe(i % 2 == 0 ? first : second);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(502, hits);
        Assert.Equal(0, runtime.SubscriptionCount);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void MultipleObserversAllocateNothingAfterWarmup()
    {
        var vm = new DerivedVm();
        var model = (IMvvmObject)(object)vm;
        var count = 0;
        PropertyChangedEventHandler increment = (_, _) => count++;
        model.PropertyChanged += increment;
        model.PropertyChanged += increment;
        vm.Value = 1;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 2; i < 502; i++)
            vm.Value = i;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(2004, count);
        Assert.Equal(0, allocated);
    }
}
