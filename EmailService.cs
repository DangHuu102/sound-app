using System;
using System.Net;
using System.Net.Mail;
using System.Threading.Tasks;
using AdysTech.CredentialManager;

namespace soundapp
{
    /// <summary>
    /// Gửi email OTP qua Gmail SMTP.
    /// Credentials được lưu trong Windows Credential Manager (DPAPI encrypted),
    /// KHÔNG bao giờ hardcode trong source code.
    /// </summary>
    public static class EmailService
    {
        // Key định danh trong Windows Credential Manager
        private const string CredentialKey = "SoundStudio_SMTP";
        private const string SenderName    = "Sound Studio";

        /// <summary>
        /// Kiểm tra xem credentials đã được lưu chưa.
        /// </summary>
        public static bool IsConfigured
        {
            get
            {
                try
                {
                    var cred = CredentialManager.GetCredentials(CredentialKey);
                    return cred != null
                        && !string.IsNullOrWhiteSpace(cred.UserName)
                        && cred.SecurePassword?.Length > 0;
                }
                catch { return false; }
            }
        }

        public static string GetConfiguredSenderEmail()
        {
            try
            {
                var cred = CredentialManager.GetCredentials(CredentialKey);
                return cred?.UserName ?? "";
            }
            catch { return ""; }
        }

        /// <summary>
        /// Lưu credentials vào Windows Credential Manager (DPAPI encrypted).
        /// Chỉ Admin được phép gọi từ trang Quản trị hệ thống.
        /// </summary>
        public static void SaveCredentials(string gmailAddress, string appPassword)
        {
            if (App.CurrentUser?.IsAdmin != true)
                throw new UnauthorizedAccessException("Chỉ tài khoản Quản trị viên (Admin) mới có quyền thay đổi cấu hình Email OTP.");

            ClearCredentials();
            string cleanPass = appPassword.Replace(" ", "").Trim();
            var cred = new NetworkCredential(gmailAddress.Trim(), cleanPass);
            CredentialManager.SaveCredentials(CredentialKey, cred);
        }

        /// <summary>
        /// Xóa credentials khỏi Windows Credential Manager.
        /// </summary>
        public static void ClearCredentials()
        {
            if (App.CurrentUser?.IsAdmin != true)
                throw new UnauthorizedAccessException("Chỉ tài khoản Quản trị viên (Admin) mới có quyền xóa cấu hình Email OTP.");

            try { CredentialManager.RemoveCredentials(CredentialKey); } catch { }
        }

        /// <summary>
        /// Gửi email OTP xác thực tài khoản.
        /// </summary>
        public static async Task<bool> SendOtpEmailAsync(string toEmail, string otpCode)
        {
            try
            {
                // Lấy credentials từ Windows Credential Manager
                var cred = CredentialManager.GetCredentials(CredentialKey);
                if (cred == null) return false;

                string senderEmail   = cred.UserName;
                string appPassword   = cred.Password;

                using var smtpClient = new SmtpClient("smtp.gmail.com")
                {
                    Port        = 587,
                    Credentials = new NetworkCredential(senderEmail, appPassword),
                    EnableSsl   = true,
                };

                string body = $@"
<!DOCTYPE html>
<html>
<body style='font-family: Segoe UI, Arial, sans-serif; background-color: #080A0F; color: #F8FAFC; padding: 30px;'>
    <div style='max-width: 480px; margin: auto; background: #121621; border-radius: 16px; padding: 38px; border: 1px solid #26314A;'>
        <div style='text-align: center; margin-bottom: 26px;'>
            <h1 style='color: #38BDF8; font-size: 26px; letter-spacing: 3px; margin: 0;'>SOUND STUDIO</h1>
            <p style='color: #94A3B8; margin: 6px 0 0 0; font-size: 13px;'>Spatial Acoustic Studio &amp; AI DJ</p>
        </div>
        <h3 style='color: #F8FAFC; text-align: center; margin: 0 0 8px 0;'>Xác thực tài khoản của bạn</h3>
        <p style='color: #94A3B8; text-align: center; font-size: 13px;'>Nhập mã OTP 6 chữ số bên dưới để hoàn tất:</p>
        <div style='text-align: center; margin: 28px 0;'>
            <span style='background: #17203A; color: #38BDF8; font-size: 34px; font-weight: bold;
                         letter-spacing: 10px; padding: 14px 28px; border-radius: 12px;
                         border: 1.5px solid #6366F1;'>{otpCode}</span>
        </div>
        <p style='color: #94A3B8; text-align: center; font-size: 12px;'>
            Mã này có hiệu lực trong <strong style='color: #F8FAFC;'>10 phút</strong>.<br/>
            Nếu bạn không thực hiện yêu cầu này trên Sound Studio, hãy bỏ qua email này.
        </p>
        <hr style='border-color: #212940; margin: 26px 0;'/>
        <p style='color: #64748B; text-align: center; font-size: 11px;'>© 2026 Sound Studio 3.0</p>
    </div>
</body>
</html>";

                using var mail = new MailMessage
                {
                    From       = new MailAddress(senderEmail, SenderName),
                    Subject    = $"[Sound Studio] Mã xác thực: {otpCode}",
                    Body       = body,
                    IsBodyHtml = true,
                };
                mail.To.Add(toEmail);

                await smtpClient.SendMailAsync(mail);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
