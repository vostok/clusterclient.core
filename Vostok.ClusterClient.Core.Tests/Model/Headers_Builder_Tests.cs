using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using Vostok.Clusterclient.Core.Model;

namespace Vostok.Clusterclient.Core.Tests.Model
{
    [TestFixture]
    internal class Headers_Builder_Tests
    {
        [TestCase(0)]
        [TestCase(32)]
        public void Empty_builder_should_return_empty_headers_and_allow_further_writes(int capacity)
        {
            var builder = new Headers.Builder(capacity);
            builder.Build().Should().BeSameAs(Headers.Empty);
            builder.Set("key", "value");
            builder.Build()["KEY"].Should().Be("value");
            Headers.Empty.Should().BeEmpty();
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(16)]
        public void Should_match_sequential_sets_across_growth_duplicates_and_overwrites(int capacity)
        {
            var builder = new Headers.Builder(capacity);
            var expected = new Headers(capacity);
            for (var i = 0; i < 36; i++)
            {
                builder.Set("key" + i, "value" + i);
                expected = expected.Set("key" + i, "value" + i);
            }
            builder.Set("KEY0", "changed").Set("KEY1", "value1");
            expected = expected.Set("KEY0", "changed").Set("KEY1", "value1");

            builder.Count.Should().Be(expected.Count);
            builder["missing"].Should().BeNull();
            builder.Build().Should().Equal(expected);
            builder.Build().Names.Should().Equal(expected.Names);
        }

        [Test]
        public void No_op_should_preserve_source_instance_name_and_value_reference()
        {
            var value = new string('x', 3);
            var source = Headers.Empty.Set("key", value);
            var builder = source.ToBuilder();
            builder.Build().Should().BeSameAs(source);
            builder.Set("KEY", new string('x', 3));

            builder.Build().Should().BeSameAs(source);
            builder.Build().Names.Should().Equal("key");
            builder["key"].Should().BeSameAs(value);
        }

        [TestCase(1)]
        [TestCase(4)]
        public void Building_and_continuing_should_preserve_all_snapshots_and_enumerators(int capacity)
        {
            var source = new Headers(capacity).Set("key", "old");
            var builder = source.ToBuilder();
            builder.Set("added", "first");
            var first = builder.Build();
            builder.Build().Should().BeSameAs(first);
            using (var iterator = first.GetEnumerator())
            {
                iterator.MoveNext().Should().BeTrue();
                builder.Set("KEY", "new").Set("later", "second");
                iterator.Current.Value.Should().Be("old");
                iterator.MoveNext().Should().BeTrue();
                iterator.Current.Value.Should().Be("first");
                iterator.MoveNext().Should().BeFalse();
            }
            var second = builder.Build();

            source.Count.Should().Be(1);
            source["key"].Should().Be("old");
            first.Count.Should().Be(2);
            first["key"].Should().Be("old");
            first["later"].Should().BeNull();
            second.Count.Should().Be(3);
            second["key"].Should().Be("new");
            builder.Set("key", "third");
            second["key"].Should().Be("new");
        }

        [Test]
        public void Forks_should_remain_independent_when_the_source_tail_is_already_occupied()
        {
            var source = new Headers(4).Set("key", "old");
            var left = source.ToBuilder();
            var right = source.Set("added", "right");
            left.Set("added", "left").Set("key", "changed");

            source.Count.Should().Be(1);
            source["key"].Should().Be("old");
            right["key"].Should().Be("old");
            right["added"].Should().Be("right");
            left.Build()["added"].Should().Be("left");
            left.Build()["key"].Should().Be("changed");
        }

        [Test]
        public void Changing_a_value_and_restoring_it_is_not_a_no_op()
        {
            var source = Headers.Empty.Set("key", "old");
            var builder = source.ToBuilder();
            var changed = builder.Set("key", "new").Build();
            var restored = builder.Set("key", "old").Build();

            restored.Should().NotBeSameAs(source);
            restored.Should().NotBeSameAs(changed);
            restored.Should().Equal(source);
            changed["key"].Should().Be("new");
        }

        [Test]
        public void Generic_value_formatting_may_publish_a_snapshot_before_the_write()
        {
            var builder = new Headers.Builder().Set("key", "old");
            Headers snapshot = null;
            builder.Set("key", new FormattingValue(() => snapshot = builder.Build()));

            snapshot["key"].Should().Be("old");
            builder.Build()["key"].Should().Be("new");
        }

        private sealed class FormattingValue
        {
            private readonly Action action;
            public FormattingValue(Action action) => this.action = action;
            public override string ToString() { action(); return "new"; }
        }
    }
}
