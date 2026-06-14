using System.Net;

namespace Lisah.API.Integrations.Dojah
{
    public class DojahException : Exception
    {
        public HttpStatusCode StatusCode { get; }
        public string? DojahError { get; }
        public DojahException(HttpStatusCode statusCode, string? dojahError, string userMessage): base(userMessage)
        {
            StatusCode = statusCode;
            DojahError = dojahError;
        }
    }
}
