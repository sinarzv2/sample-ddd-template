using Api.Common.Middlewares;
using Application.Common.Exceptions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Xunit;

namespace Api.IntegrationTests;

public class CustomExceptionHandlerMiddlewareTests
{
    public static TheoryData<Exception> Exceptions => new()
    {
        new MultiplyMessageException(new List<string> { "disposable validation error" }),
        new SecurityTokenExpiredException(),
        new UnauthorizedAccessException(),
        new InvalidOperationException()
    };

    [Theory]
    [MemberData(nameof(Exceptions))]
    public async Task Rethrows_the_original_exception_without_changing_a_started_response(Exception exception)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/test";
        context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
        using var body = new MemoryStream();
        body.WriteByte(42);
        context.Response.Body = body;
        var middleware = new CustomExceptionHandlerMiddleware(_ => Task.FromException(exception),
            Mock.Of<IWebHostEnvironment>(), NullLogger<CustomExceptionHandlerMiddleware>.Instance);

        var actual = await Record.ExceptionAsync(() => middleware.Invoke(context));

        Assert.Same(exception, actual);
        Assert.Equal(StatusCodes.Status202Accepted, context.Response.StatusCode);
        Assert.Equal("text/plain", context.Response.ContentType);
        Assert.Equal(new byte[] { 42 }, body.ToArray());
    }

    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public StartedResponseFeature()
        {
            StatusCode = StatusCodes.Status202Accepted;
            Headers.ContentType = "text/plain";
        }

        public override bool HasStarted => true;
    }
}
