
using FirebaseAdmin.Messaging;

namespace StaffWork_Track.Services
{
    public class FirebaseNotificationService
    {
        public async Task<string> SendNotificationAsync(
            string deviceToken,
            string title,
            string body)
        {
            if (string.IsNullOrWhiteSpace(deviceToken))
            {
                throw new ArgumentException("Device token is required.");
            }

            var message = new Message
            {
                Token = deviceToken,

                Notification = new FirebaseAdmin.Messaging.Notification
                {
                    Title = title,
                    Body = body
                },

                Android = new AndroidConfig
                {
                    Priority = Priority.High
                }
            };

            try
            {
                return await FirebaseMessaging.DefaultInstance.SendAsync(message);
            }
            catch (FirebaseMessagingException ex)
                when (ex.MessagingErrorCode == MessagingErrorCode.Unregistered)
            {
                Console.WriteLine("Firebase token is invalid or expired.");
                throw;
            }
        }
    }
}
