using Lisah.API.Entities;

namespace Lisah.API.Dtos
{
    public readonly record struct LedgerPostResult(LedgerPostStatus Status, LedgerEntryEntity? Entry)
    {
        public bool Applied => Status == LedgerPostStatus.Applied;
        public bool DuplicateIgnored => Status == LedgerPostStatus.DuplicateIgnored;
        public bool InsufficientFunds => Status == LedgerPostStatus.InsufficientFunds;
    }
}
