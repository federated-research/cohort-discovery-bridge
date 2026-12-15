namespace CofindBridge.Configuration
{
    /// <summary>
    /// Credentials for Cohort Discovery's main admin API.
    /// </summary>
    public class CohortDiscoveryAdminOptions
    {
        public const string SectionName = "CohortDiscoveryAdmin";
        public string BaseUrl { get; set; } = string.Empty;
        public string AdminEmail { get; set; } = string.Empty;
        public string AdminPassword { get; set; } = string.Empty;
        public string QueryContextType { get; set; } = "bunny";
    }
}
