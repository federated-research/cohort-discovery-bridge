namespace CofindBridge.Models
{
    public class DirectorGovernanceConfig
    {
        public int ConsortiumId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public List<GovernanceTre> ConsortiumTres { get; set; } = new();
        public List<GovernanceProduct> EnabledProducts { get; set; } = new();
        public List<GovernanceUser> PresentUsers { get; set; } = new();
    }

    public class GovernanceTre
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Code { get; set; }
        public string? OtherInformation { get; set; }
    }

    public class GovernanceProduct
    {
        public int Id { get; set; }
        public GovernanceProductMetadata? ProductMetadata { get; set; }
        public List<int> AssignedTres { get; set; } = new();
    }

    public class GovernanceProductMetadata
    {
        public string? Name { get; set; }
        public string? Version { get; set; }
    }

    public class GovernanceUser
    {
        public int Id { get; set; }
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? Role { get; set; }
        public int RepresentedTreId { get; set; }
    }
}
