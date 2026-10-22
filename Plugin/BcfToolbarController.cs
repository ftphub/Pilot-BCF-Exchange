using System;
using System.Linq;
using System.Windows;
using Ascon.Pilot.Bim.SDK.ModelStorage;
using Ascon.Pilot.Bim.SDK.ModelTab;
using Ascon.Pilot.Bim.SDK.ModelTab.Toolbar;
using Ascon.Pilot.Bim.SDK.ModelViewer;
using Ascon.Pilot.SDK;
using PilotBcfExchange.Infrastructure;
using PilotBcfExchange.UI;

namespace PilotBcfExchange.Plugin
{
    internal sealed class BcfToolbarController : IDisposable
    {
        private IModelTab _modelTab;
        private readonly IObjectsRepository _objectsRepository;
        private readonly IMessagesRepository _messagesRepository;
        private readonly IObjectModifier _objectModifier;
        private readonly IMessageBuilder _messageBuilder;
        private readonly IModelStorageProvider _modelStorageProvider;
        private IToolbarButtonItem _toolbarButton;
        private IModelStorage _modelStorage;

        public BcfToolbarController(
            IModelTab modelTab,
            IObjectsRepository objectsRepository,
            IMessagesRepository messagesRepository,
            IObjectModifier objectModifier,
            IMessageBuilder messageBuilder,
            IModelStorageProvider modelStorageProvider)
        {
            _modelTab = modelTab;
            _objectsRepository = objectsRepository;
            _messagesRepository = messagesRepository;
            _objectModifier = objectModifier;
            _messageBuilder = messageBuilder;
            _modelStorageProvider = modelStorageProvider;
        }

        public IModelViewer ModelViewer { get; private set; }

        public void AddToolbarItem()
        {
            var manager = _modelTab.GetToolbarManager();
            manager.AddSeparator(manager.GetItems().Count());
            _toolbarButton = manager.AddToolbarButtonItem(manager.GetItems().Count());
            _toolbarButton.Title = "BCF";
            _toolbarButton.Tooltip = "Открыть Pilot BCF Exchange: импорт, экспорт, сравнение и синхронизация замечаний через BCF XML 2.1. Кнопка доступна после загрузки BIM-модели.";
            _toolbarButton.Icon = IconLoader.GetIcon("bcf_icon.svg");
            _toolbarButton.IsTitleVisible = true;
            _toolbarButton.IsEnabled = false;
            _toolbarButton.OnClick = OpenExportWindow;
        }

        public void OnModelLoaded(IModelViewer modelViewer)
        {
            if (_modelTab == null || _modelTab.Id != modelViewer.TabId)
                return;

            DisposeStorage();
            ModelViewer = modelViewer;
            _modelStorage = _modelStorageProvider.GetStorage(modelViewer.ModelId);
            _modelStorage.Loaded += OnStorageLoaded;
            _toolbarButton.IsEnabled = _modelStorage.IsLoaded;
        }

        public void OnModelClosed(IModelViewer modelViewer)
        {
            if (_modelTab == null || _modelTab.Id != modelViewer.TabId)
                return;

            ModelViewer = null;
            if (_toolbarButton != null)
                _toolbarButton.IsEnabled = false;
            DisposeStorage();
        }

        private void OnStorageLoaded(object sender, EventArgs e)
        {
            if (_toolbarButton == null)
                return;

            Application.Current.Dispatcher.BeginInvoke((Action)(() => _toolbarButton.IsEnabled = true));
        }

        private void OpenExportWindow()
        {
            if (ModelViewer == null || _modelStorage == null || !_modelStorage.IsLoaded)
            {
                MessageBox.Show("Модель или хранилище модели ещё не загружены.", "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var window = new ExportWindow(
                ModelViewer,
                _modelStorage,
                _objectsRepository,
                _messagesRepository,
                _objectModifier,
                _messageBuilder);

            if (Application.Current != null && Application.Current.MainWindow != null)
                window.Owner = Application.Current.MainWindow;

            window.ShowDialog();
        }

        private void DisposeStorage()
        {
            if (_modelStorage == null)
                return;

            _modelStorage.Loaded -= OnStorageLoaded;
            _modelStorage.Dispose();
            _modelStorage = null;
        }

        public void Dispose()
        {
            DisposeStorage();
            ModelViewer = null;
            _toolbarButton = null;
            _modelTab = null;
        }
    }
}
