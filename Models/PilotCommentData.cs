using System;

namespace PilotBcfExchange.Models
{
    public sealed class PilotCommentData
    {
        public Guid Id { get; set; }
        public Guid PilotMessageId { get; set; }
        public DateTime Date { get; set; }
        public string Author { get; set; }
        public string Text { get; set; }
    }
}
