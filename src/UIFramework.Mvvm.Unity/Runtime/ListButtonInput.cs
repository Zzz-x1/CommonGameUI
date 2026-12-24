using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace UIFramework.Mvvm.Unity
{
    // Button.onClick does not identify the press that produced it. Listen to the
    // native pointer/submit events so a release cannot activate a recycled card.
    [AddComponentMenu("")]
    internal sealed class ListButtonInput : MonoBehaviour, ICommandTarget,
        IPointerDownHandler, IPointerClickHandler, ISubmitHandler
    {
        private readonly HashSet<int> _pressed = new HashSet<int>();
        internal Button Button;

        public event Action Invoked;

        public void OnPointerDown(PointerEventData data)
        {
            if (data.button == PointerEventData.InputButton.Left && Button.IsInteractable())
                _pressed.Add(data.pointerId);
        }

        public void OnPointerClick(PointerEventData data)
        {
            if (data.button == PointerEventData.InputButton.Left && _pressed.Remove(data.pointerId))
                InvokeCommand();
        }

        public void OnSubmit(BaseEventData data)
        {
            InvokeCommand();
        }

        private void InvokeCommand()
        {
            if (Button.isActiveAndEnabled && Button.IsInteractable()) Invoked?.Invoke();
        }

        public void SetEnabled(bool enabled)
        {
            Button.interactable = enabled;
        }

        private void OnDisable()
        {
            _pressed.Clear();
        }

        public void Dispose()
        {
            _pressed.Clear();
            Invoked = null;
        }
    }
}
