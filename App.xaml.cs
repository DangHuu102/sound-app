using System;
using System.Windows;

namespace soundapp
{
    public partial class App : System.Windows.Application
    {
        public static User? CurrentUser { get; set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            try
            {
                DatabaseManager.InitializeDatabase();
                CurrentUser = DatabaseManager.LoadRememberedUser();
            }
            catch { }
        }
    }
}
