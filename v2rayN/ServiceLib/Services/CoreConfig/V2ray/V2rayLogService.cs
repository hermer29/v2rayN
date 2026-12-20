namespace ServiceLib.Services.CoreConfig;

public partial class CoreConfigV2rayService
{
    private void GenLog()
    {
        try
        {
            if (context.RoutingDiagnostics is not null)
            {
                _coreConfig.log.loglevel = _config.CoreBasicItem.Loglevel == "debug" ? "debug" : "info";
                _coreConfig.log.error = null;
                _coreConfig.log.access = _config.CoreBasicItem.LogEnabled
                    ? Utils.GetLogPath($"Vaccess_{DateTime.Now:yyyy-MM-dd}.txt")
                    : null;
            }
            else if (_config.CoreBasicItem.LogEnabled)
            {
                var dtNow = DateTime.Now;
                _coreConfig.log.loglevel = _config.CoreBasicItem.Loglevel;
                _coreConfig.log.access = Utils.GetLogPath($"Vaccess_{dtNow:yyyy-MM-dd}.txt");
                _coreConfig.log.error = Utils.GetLogPath($"Verror_{dtNow:yyyy-MM-dd}.txt");
            }
            else
            {
                _coreConfig.log.loglevel = _config.CoreBasicItem.Loglevel;
                _coreConfig.log.access = null;
                _coreConfig.log.error = null;
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }
}
