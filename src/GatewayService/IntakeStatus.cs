namespace GatewayService
{
    public enum IntakeStatus
    {
        PendingClassification = 0,
        Created = 1,
        RejectedAsSpam = 2,
        ManualReview = 3,
        Failed = 4,
        Completed = 5
    }
}