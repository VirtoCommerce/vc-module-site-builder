using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace VirtoCommerce.SiteBuilder.Web.Controllers.Api;

/// <summary>
/// Answers a body over the action's <see cref="RequestSizeLimitAttribute"/> with 400 and what is too large, as <c>PUT catalog</c> does: a body
/// bound by MVC is read before the action runs, so the action cannot.
/// </summary>
internal sealed class OversizeRequestAttribute(string subject, int megabytes) : ExceptionFilterAttribute
{
    /// <summary>The megabyte of every request limit, as the messages name it.</summary>
    public const int BytesInMegabyte = 1024 * 1024;

    public string Subject { get; } = subject;

    public int Megabytes { get; } = megabytes;

    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
        {
            context.Result = new BadRequestObjectResult(new { error = string.Create(CultureInfo.InvariantCulture, $"The {Subject} is larger than {Megabytes} MB.") });
            context.ExceptionHandled = true;
        }
    }
}
