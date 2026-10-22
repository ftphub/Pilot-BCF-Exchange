using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Linq;
using Ascon.Pilot.Bim.SDK;
using Ascon.Pilot.Bim.SDK.Model;
using Ascon.Pilot.Bim.SDK.ModelStorage;
using Ascon.Pilot.Bim.SDK.ModelTab;
using Ascon.Pilot.SDK;

namespace PilotBcfExchange.Plugin
{
    [Export(typeof(IDataPlugin))]
    public sealed class PilotBcfExchangePlugin : IDataPlugin
    {
        private readonly ITabsManager _tabsManager;
        private readonly IModelManager _modelManager;
        private readonly IObjectsRepository _objectsRepository;
        private readonly IMessagesRepository _messagesRepository;
        private readonly IObjectModifier _objectModifier;
        private readonly IMessageBuilder _messageBuilder;
        private readonly IModelStorageProvider _modelStorageProvider;
        private readonly IDictionary<Guid, BcfToolbarController> _controllers = new Dictionary<Guid, BcfToolbarController>();

        [ImportingConstructor]
        public PilotBcfExchangePlugin(
            IPilotServiceProvider pilotServiceProvider,
            IObjectsRepository objectsRepository,
            IMessagesRepository messagesRepository,
            IObjectModifier objectModifier,
            IMessageBuilder messageBuilder)
        {
            _objectsRepository = objectsRepository;
            _messagesRepository = messagesRepository;
            _objectModifier = objectModifier;
            _messageBuilder = messageBuilder;
            _tabsManager = pilotServiceProvider.GetServices<ITabsManager>().First();
            _modelManager = pilotServiceProvider.GetServices<IModelManager>().First();
            _modelStorageProvider = pilotServiceProvider.GetServices<IModelStorageProvider>().First();

            foreach (var modelTab in _tabsManager.GetTabs().OfType<IModelTab>())
                AddController(modelTab);

            _tabsManager.TabOpened += OnTabOpened;
            _modelManager.ModelLoaded += OnModelLoaded;
            _modelManager.ModelClosed += OnModelClosed;
        }

        private void OnTabOpened(object sender, TabEventArgs e)
        {
            var modelTab = e.Tab as IModelTab;
            if (modelTab != null)
                AddController(modelTab);
        }

        private void AddController(IModelTab modelTab)
        {
            if (_controllers.ContainsKey(modelTab.Id))
                return;

            var controller = new BcfToolbarController(
                modelTab,
                _objectsRepository,
                _messagesRepository,
                _objectModifier,
                _messageBuilder,
                _modelStorageProvider);
            controller.AddToolbarItem();
            _controllers.Add(modelTab.Id, controller);

            if (modelTab.ModelViewer != null)
                controller.OnModelLoaded(modelTab.ModelViewer);

            modelTab.Disposed += (sender, args) => RemoveController(modelTab.Id);
        }

        private void OnModelLoaded(object sender, ModelEventArgs e)
        {
            BcfToolbarController controller;
            if (_controllers.TryGetValue(e.Viewer.TabId, out controller))
                controller.OnModelLoaded(e.Viewer);
        }

        private void OnModelClosed(object sender, ModelEventArgs e)
        {
            BcfToolbarController controller;
            if (_controllers.TryGetValue(e.Viewer.TabId, out controller))
                controller.OnModelClosed(e.Viewer);
        }

        private void RemoveController(Guid tabId)
        {
            BcfToolbarController controller;
            if (!_controllers.TryGetValue(tabId, out controller))
                return;

            controller.Dispose();
            _controllers.Remove(tabId);
        }
    }
}
