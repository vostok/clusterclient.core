#if NET6_0_OR_GREATER
using System;
using System.Linq;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Filters;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using NUnit.Framework;
using Vostok.Clusterclient.Core.Model;

namespace Vostok.Clusterclient.Core.Tests.Model
{
    [TestFixture, Explicit("Runs BenchmarkDotNet in separate processes."), NonParallelizable]
    public class Headers_Builder_Benchmarks
    {
        [Test]
        public void CompareExisting() => Run<HeadersBuilderExistingBenchmarks>(ScanJob(), benchmark =>
            (HeadersBuilderExistingBenchmarksBase.Changes)benchmark.Parameters["Change"] != HeadersBuilderExistingBenchmarksBase.Changes.NoOp ||
            new[] {1, 3, 8}.Contains((int)benchmark.Parameters["Writes"]));

        [Test]
        public void CompareCreation() => Run<HeadersBuilderCreationBenchmarks>(ScanJob(), _ => true);

        [Test]
        public void CompareCpu() => Run<HeadersBuilderCpuBenchmarks>(Job.MediumRun.WithInvocationCount(1).WithUnrollFactor(1), benchmark =>
        {
            var layout = (string)benchmark.Parameters["Initial"];
            var writes = (int)benchmark.Parameters["Writes"];
            var change = (HeadersBuilderExistingBenchmarksBase.Changes)benchmark.Parameters["Change"];
            return (change == HeadersBuilderExistingBenchmarksBase.Changes.Append &&
                    new[] {"4/8", "16/32", "64/128"}.Contains(layout) && new[] {2, 3, 4, 8}.Contains(writes)) ||
                   (change == HeadersBuilderExistingBenchmarksBase.Changes.Overwrite &&
                    new[] {"4/4", "16/16", "64/64"}.Contains(layout) && new[] {1, 2, 3}.Contains(writes));
        });

        private static Job ScanJob() => Job.ShortRun.WithIterationCount(7).WithInvocationCount(1).WithUnrollFactor(1);

        private static void Run<T>(Job job, Func<BenchmarkDotNet.Running.BenchmarkCase, bool> filter)
        {
#if DEBUG
            Assert.Fail("Run the benchmark with -c Release.");
#endif
            var config = ManualConfig.Create(DefaultConfig.Instance)
                .WithOptions(ConfigOptions.DisableOptimizationsValidator)
                .AddJob(job.WithArguments(new Argument[] {new MsBuildArgument($"/p:TargetFrameworks=net{Environment.Version.Major}.0")}))
                .AddFilter(new SimpleFilter(filter));
            var summary = BenchmarkRunner.Run<T>(config);
            Assert.That(summary.HasCriticalValidationErrors, Is.False);
            Assert.That(summary.Reports, Is.Not.Empty);
            Assert.That(summary.Reports.All(report => report.Success), Is.True);
        }
    }

    public abstract class HeadersBuilderExistingBenchmarksBase
    {
        private readonly Consumer consumer = new Consumer();
        private Headers[] inputs;
        private string[] initialNames;
        private string[] initialValues;
        private string[] names;
        private string[] values;
        private int capacity;

        protected abstract int BatchSize { get; }

        // Count/capacity: packed, spare capacity, and a partially filled real-world size.
        [Params("4/4", "4/8", "12/16", "16/16", "16/32", "32/32", "32/64", "64/64", "64/128")]
        public string Initial { get; set; }

        [Params(1, 2, 3, 4, 6, 8, 16)]
        public int Writes { get; set; }

        [ParamsAllValues]
        public Changes Change { get; set; }

        [GlobalSetup]
        public void Setup()
        {
            var parts = Initial.Split('/');
            var count = int.Parse(parts[0]);
            capacity = int.Parse(parts[1]);
            initialNames = Enumerable.Range(0, count).Select(i => "header-" + i).ToArray();
            initialValues = Enumerable.Range(0, count).Select(i => "original-" + i).ToArray();
            names = new string[Writes];
            values = new string[Writes];
            for (var i = 0; i < Writes; i++)
            {
                var index = count - 1 - i % count;
                names[i] = Change == Changes.Append ? "added-" + i : initialNames[index].ToUpperInvariant();
                values[i] = Change == Changes.NoOp ? new string(initialValues[index].ToCharArray()) : "updated-" + i;
            }
            inputs = new Headers[BatchSize];
            // Iterations are batches with one invocation. Warm both loop bodies and
            // callees before timing, allowing asynchronous tiered JIT/PGO to settle.
            Prepare(); SequentialCore();
            Prepare(); BuilderCore();
            System.Threading.Thread.Sleep(200);
            Prepare(); SequentialCore();
            Prepare(); BuilderCore();
            System.Threading.Thread.Sleep(100);
        }

        [IterationSetup]
        public void Prepare()
        {
            // A snapshot's hidden tail is occupied by the first immutable append.
            // Fresh inputs per operation/iteration prevent measuring later forks instead.
            for (var i = 0; i < inputs.Length; i++)
            {
                var builder = new Headers.Builder(capacity);
                for (var j = 0; j < initialNames.Length; j++) builder.Set(initialNames[j], initialValues[j]);
                inputs[i] = builder.Build();
            }
        }

        protected void SequentialCore()
        {
            foreach (var input in inputs)
            {
                var headers = input;
                for (var i = 0; i < Writes; i++) headers = headers.Set(names[i], values[i]);
                consumer.Consume(headers);
            }
        }

        protected void BuilderCore()
        {
            foreach (var input in inputs)
            {
                var builder = input.ToBuilder();
                for (var i = 0; i < Writes; i++) builder.Set(names[i], values[i]);
                consumer.Consume(builder.Build());
            }
        }

        public enum Changes { Append, Overwrite, NoOp }
    }

    [MemoryDiagnoser]
    public class HeadersBuilderExistingBenchmarks : HeadersBuilderExistingBenchmarksBase
    {
        protected override int BatchSize => 4096;
        [Benchmark(Baseline = true, OperationsPerInvoke = 4096)]
        public void Sequential() => SequentialCore();
        [Benchmark(OperationsPerInvoke = 4096)]
        public void Builder() => BuilderCore();
    }

    [MemoryDiagnoser]
    public class HeadersBuilderCpuBenchmarks : HeadersBuilderExistingBenchmarksBase
    {
        protected override int BatchSize => 32768;
        [Benchmark(Baseline = true, OperationsPerInvoke = 32768)]
        public void Sequential() => SequentialCore();
        [Benchmark(OperationsPerInvoke = 32768)]
        public void Builder() => BuilderCore();
    }

    [MemoryDiagnoser]
    public class HeadersBuilderCreationBenchmarks
    {
        private readonly Consumer consumer = new Consumer();
        private string[] names;
        private string[] values;

        [Params(0, 1, 2, 3, 4, 8, 16, 32)]
        public int Writes { get; set; }

        [Params(false, true)]
        public bool Presized { get; set; }

        [GlobalSetup]
        public void Setup()
        {
            names = Enumerable.Range(0, Writes).Select(i => "header-" + i).ToArray();
            values = Enumerable.Range(0, Writes).Select(i => "value-" + i).ToArray();
            Sequential(); Builder();
            System.Threading.Thread.Sleep(200);
            Sequential(); Builder();
            System.Threading.Thread.Sleep(100);
        }

        [Benchmark(Baseline = true, OperationsPerInvoke = 32768)]
        public void Sequential()
        {
            for (var operation = 0; operation < 32768; operation++)
            {
                var headers = Presized ? new Headers(Writes) : Headers.Empty;
                for (var i = 0; i < Writes; i++) headers = headers.Set(names[i], values[i]);
                consumer.Consume(headers);
            }
        }

        [Benchmark(OperationsPerInvoke = 32768)]
        public void Builder()
        {
            for (var operation = 0; operation < 32768; operation++)
            {
                var builder = new Headers.Builder(Presized ? Writes : 0);
                for (var i = 0; i < Writes; i++) builder.Set(names[i], values[i]);
                consumer.Consume(builder.Build());
            }
        }
    }
}
#endif
