using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using NSubstitute;
using NUnit.Framework;
using Vostok.Clusterclient.Core.Model;
using Vostok.Clusterclient.Core.Modules;
using Vostok.Clusterclient.Core.Transforms;

namespace Vostok.Clusterclient.Core.Tests.Modules
{
    [TestFixture]
    internal class ResponseTransformationModule_Tests
    {
        private IRequestContext context;
        private Response response1;
        private Response response2;
        private Response response3;
        private ClusterResult initialResult;
        private Func<IRequestContext, Task<ClusterResult>> nextModule;

        private IResponseTransform transform1;
        private IResponseTransform transform2;
        private List<IResponseTransform> transforms;
        private ResponseTransformationModule module;

        [SetUp]
        public void TestSetup()
        {
            context = Substitute.For<IRequestContext>();
            context.Request.Returns(Request.Get("foo/bar"));

            response1 = new Response(ResponseCode.Ok);
            response2 = new Response(ResponseCode.Ok);
            response3 = new Response(ResponseCode.Ok);

            initialResult = new ClusterResult(ClusterResultStatus.Success, new List<ReplicaResult>(), response1, context.Request);
            nextModule = _ => Task.FromResult(initialResult);

            transform1 = Substitute.For<IResponseTransform>();
            transform1.Transform(Arg.Any<Response>()).Returns(response2);

            transform2 = Substitute.For<IResponseTransform>();
            transform2.Transform(Arg.Any<Response>()).Returns(response3);

            transforms = new List<IResponseTransform> {transform1, transform2};

            module = new ResponseTransformationModule(transforms);
        }

        [Test]
        public void Should_not_modify_response_if_transforms_list_is_null()
        {
            module = new ResponseTransformationModule(null);

            Execute().Should().BeSameAs(initialResult);
        }

        [Test]
        public void Should_not_modify_response_if_transforms_list_is_empty()
        {
            transforms.Clear();

            Execute().Should().BeSameAs(initialResult);
        }

        [Test]
        public void Should_apply_all_response_transforms_in_order()
        {
            Execute().Response.Should().BeSameAs(response3);

            Received.InOrder(
                () =>
                {
                    transform1.Transform(response1);
                    transform2.Transform(response2);
                });
        }

        [Test]
        public void Should_preserve_result_status()
        {
            Execute().Status.Should().Be(initialResult.Status);
        }

        [Test]
        public void Should_preserve_replica_results()
        {
            Execute().ReplicaResults.Should().BeSameAs(initialResult.ReplicaResults);
        }

        [TestCase(ResponseCode.Ok)]
        [TestCase(ResponseCode.NotFound)]
        public void Should_update_only_the_selected_replica_after_all_transforms(ResponseCode finalCode)
        {
            var other = new ReplicaResult(new Uri("http://first"), Responses.Ok, ResponseVerdict.Reject, TimeSpan.Zero);
            var selected = new ReplicaResult(new Uri("http://second"), response1, ResponseVerdict.Accept, TimeSpan.FromSeconds(1));
            var attempts = Array.AsReadOnly(new[] {other, selected});
            initialResult = new ClusterResult(ClusterResultStatus.Success, attempts, response1, context.Request);
            var transformed = new Response(finalCode);
            transform2.Transform(response2).Returns(transformed);

            var result = Execute();

            result.Replica.Should().BeSameAs(selected.Replica);
            result.Response.Should().BeSameAs(transformed);
            result.ReplicaResults[0].Should().BeSameAs(other);
            var updated = result.ReplicaResults[1];
            updated.Response.Should().BeSameAs(transformed);
            updated.Replica.Should().BeSameAs(selected.Replica);
            updated.Time.Should().Be(selected.Time);
            updated.Verdict.Should().Be(selected.Verdict);
            initialResult.ReplicaResults[1].Should().BeSameAs(selected);
            initialResult.Response.Should().BeSameAs(response1);
        }

        [Test]
        public void Should_keep_the_selected_replica_when_another_attempt_used_the_cached_response()
        {
            var other = new ReplicaResult(new Uri("http://first"), Responses.Ok, ResponseVerdict.Reject, TimeSpan.Zero);
            var selected = new ReplicaResult(new Uri("http://second"), response1, ResponseVerdict.Accept, TimeSpan.Zero);
            initialResult = new ClusterResult(ClusterResultStatus.Success, new[] {other, selected}, response1, context.Request);
            transform2.Transform(response2).Returns(Responses.Ok);

            var result = Execute();

            result.Replica.Should().BeSameAs(selected.Replica);
            result.ReplicaResults[0].Should().BeSameAs(other);
            result.ReplicaResults[1].Response.Should().BeSameAs(Responses.Ok);

            result.WithSelectedResponse(response3).Replica.Should().BeSameAs(selected.Replica);
        }

        [Test]
        public void Should_not_replace_an_unrelated_response_with_the_same_code()
        {
            var attempts = new[] {new ReplicaResult(new Uri("http://first"), Responses.Ok, ResponseVerdict.Accept, TimeSpan.Zero)};
            initialResult = new ClusterResult(ClusterResultStatus.Success, attempts, response1, context.Request);

            var result = Execute();

            result.Response.Should().BeSameAs(response3);
            result.ReplicaResults.Should().BeSameAs(attempts);
        }

        [Test]
        public void Should_not_rewrite_an_attempt_matching_a_generated_response()
        {
            var attempts = new[] {new ReplicaResult(new Uri("http://first"), Responses.Timeout, ResponseVerdict.Reject, TimeSpan.Zero)};
            initialResult = new ClusterResult(ClusterResultStatus.TimeExpired, attempts, null, context.Request);

            var result = Execute();

            result.Response.Should().BeSameAs(response3);
            result.ReplicaResults.Should().BeSameAs(attempts);
        }

        [Test]
        public void Should_preserve_request_object_in_result()
        {
            Execute().Request.Should().BeSameAs(initialResult.Request);
        }

        [Test]
        public void Should_preserve_whole_result_object_if_response_does_not_get_changed()
        {
            transform2.Transform(Arg.Any<Response>()).Returns(initialResult.Response);

            Execute().Should().BeSameAs(initialResult);
        }

        private ClusterResult Execute()
        {
            return module.ExecuteAsync(context, nextModule).GetAwaiter().GetResult();
        }
    }
}