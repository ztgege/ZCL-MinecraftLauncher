using System.Windows;

namespace ZCL.Pages;

public abstract class PageBase
{
    protected readonly MainWindow Shell;

    protected PageBase(MainWindow shell)
    {
        Shell = shell;
    }

    public abstract FrameworkElement Build();

    /// <summary>页面滚动时回调，用于列表分批加载</summary>
    public virtual void OnScrolled(double offset, double extent, double viewport) { }

    public virtual void OnTaskChanged(string taskId) { }

    public virtual void OnModChanged(string projectId) { }
}
