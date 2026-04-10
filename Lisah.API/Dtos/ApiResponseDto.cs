namespace Lisah.API.Dtos
{
    public abstract class ApiResponseDto
    {
        public bool Success { get; init; }
        public abstract int StatusCode { get; init; }
    }
}
