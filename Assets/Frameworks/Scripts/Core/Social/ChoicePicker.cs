using R3;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using Frameworks.Scripts.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A choice between two options (Public / Private, Member / Admin), shown as two tab-style buttons with a
    // hint underneath for the selected one.
    public class ChoicePicker : MonoBehaviour
    {
        [FormerlySerializedAs("publicOption")] [SerializeField] private Button firstOption;
        [FormerlySerializedAs("privateOption")] [SerializeField] private Button secondOption;
        [SerializeField] private TMP_Text hintLabel;
        [SerializeField] [TextArea] private string firstHint;
        [SerializeField] [TextArea] private string secondHint;

        // secondSelected is true while the second option is chosen.
        public void Bind(ReactiveProperty<bool> secondSelected, Component owner)
        {
            firstOption.OnClickAsObservable().Subscribe(_ => secondSelected.Value = false).AddTo(owner);
            secondOption.OnClickAsObservable().Subscribe(_ => secondSelected.Value = true).AddTo(owner);
            secondSelected.Subscribe(value =>
            {
                UIUtil.SetTabSelected(firstOption, !value);
                UIUtil.SetTabSelected(secondOption, value);
                if (hintLabel != null)
                {
                    var hint = value ? secondHint : firstHint;
                    hintLabel.text = hint;
                    hintLabel.gameObject.SetActive(!string.IsNullOrEmpty(hint));
                }
            }).AddTo(owner);
        }
    }
}
