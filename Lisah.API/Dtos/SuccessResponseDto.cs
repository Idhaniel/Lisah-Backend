namespace Lisah.API.Dtos
{
    public sealed class SuccessResponseDto<TData> : ApiResponseDto
    {
        /// <summary>
        /// Indicates that the request was successful.
        /// Always true for this DTO.
        /// </summary>
        public SuccessResponseDto()
        {
            Success = true;
        }

        /// <summary>
        /// The actual data returned from the request.
        /// </summary>
        public TData Data { get; set; }

        /// <summary>
        /// HTTP status code of the response.
        /// </summary>
        public override int StatusCode { get; init; }
    }
}
