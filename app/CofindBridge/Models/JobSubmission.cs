using System.ComponentModel.DataAnnotations.Schema;

namespace CofindBridge.Models;

[Table("JobSubmissions")]
public class JobSubmission
{
    public int Id { get; set; }

    public string JobUuid { get; set; } = string.Empty;

    public string CollectionId { get; set; } = string.Empty;

    public string ProtocolVersion { get; set; } = string.Empty;

    public JobSubmissionType JobType { get; set; }

    public string QueueSuffix { get; set; } = string.Empty;

    public string TesTaskId { get; set; } = string.Empty;

    public int TesSubmissionId { get; set; }

    public JobSubmissionStatus Status { get; set; }

    public DateTime SubmittedAt { get; set; }

    public DateTime ExpiresAt { get; set; }

    public DateTime? LastPolledAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public string? ErrorMessage { get; set; }
}

public enum JobSubmissionStatus
{
    Submitted = 0,
    Polling = 1,
    Completed = 2,
    Failed = 3,
    Expired = 4
}

public enum JobSubmissionType
{
    Availability = 0,
    Distribution = 1
}
