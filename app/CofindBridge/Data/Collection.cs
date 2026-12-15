namespace CofindBridge.Data
{
    public class Collection
    {
        public string CollectionId { get; set; } = string.Empty;
        public int ConsortiumId { get; set; }

        public string TreName { get; set; } = string.Empty;

        // The TRE's CollectionHost credentials in Cohort Discovery
        public string? TaskApiClientId { get; set; }
        public string? TaskApiClientSecret { get; set; }

        public bool Enabled { get; set; }

        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
