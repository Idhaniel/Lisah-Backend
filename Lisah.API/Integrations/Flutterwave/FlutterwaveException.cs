using System.Net;

namespace Lisah.API.Integrations.Flutterwave
{
    /// <summary>
    /// Thrown when Flutterwave returns a non-success envelope or a transport error occurs.
    /// Mirrors your existing DojahException so controllers can map it the same way.
    /// </summary>
    public sealed class FlutterwaveException : Exception
    {
        public HttpStatusCode StatusCode { get; }

        /// <summary>The raw body Flutterwave returned, for logging/debugging. Do not show this to end users.</summary>
        public string? RawBody { get; }

        public FlutterwaveException(string message, HttpStatusCode statusCode, string? rawBody = null, Exception? inner = null)
            : base(message, inner)
        {
            StatusCode = statusCode;
            RawBody = rawBody;
        }
    }
}
