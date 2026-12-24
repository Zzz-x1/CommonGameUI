using Transitions = global::UIFramework.Transitions;
using UINode = global::UIFramework.UINode;
using EngineUI = global::UIFramework.Unity;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UIFramework;
using UIFramework.Unity;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Unity;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace StarCourt.UnityDemo
{
public sealed class ItemView : EngineUI.UINode<int>
    {
        private ViewBindings _bindings;
        protected override Task OnInitializeAsync(CancellationToken token)
        {
            _bindings = new ViewBindings(this);
            var vm = this.CreateViewModel<ClientItemVm>("Item"); vm.Initialize(UnityClient.Instance.Store, Parameters);
            var item = vm.AsSource();
            var bind = this.GetBinder();
            bind.Text(this.GetControl<Text>("Panel/Title"), item.Name);
            bind.Text(this.GetControl<Text>("Panel/Text"), item.Description);
            bind.Text(this.GetControl<Text>("Panel/Favorite/Text"), item.FavoriteLabel);
            bind.Command(this.GetControl<Button>("Panel/Favorite"), item.ToggleFavorite);
            _bindings.Button("Panel/Compare", () => UnityClient.Instance.CompareAsync(Parameters));
            _bindings.Button("Panel/Back", UnityClient.Instance.BackAsync);
            return Task.CompletedTask;
        }
        protected override Task OnEnteringAsync(LifecycleContext context, CancellationToken token)
        {
            this.GetViewModel<ClientItemVm>("Item").SelectItem(Parameters);
            RefreshComparison(); return Task.CompletedTask;
        }
        protected override Task OnDisposeAsync() { _bindings.Dispose(); return Task.CompletedTask; }
        public void RefreshComparison() => this.GetControl<Button>("Panel/Compare").interactable = UnityClient.Instance.Windows.Children.Count < 2;
    }
}
