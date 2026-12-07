using UnityEngine;
using TMPro;

namespace HR.UI{
public class MessageComponent : MonoBehaviour
{
    [SerializeField] TMP_Text Message_Text;
    string userName;
    string message;
    public void SetString(string userName, string message)
    {
        Message_Text.text = $"{userName} : {message}";
    }
    // Join/leave and other announcements - no "userName : " prefix, styled
    // distinctly from player chat so it reads as a system notice.
    public void SetSystemString(string message)
    {
        Message_Text.text = message;
        Message_Text.alignment = TMPro.TextAlignmentOptions.Left;
        Message_Text.fontStyle = TMPro.FontStyles.Italic;
        Message_Text.color = new Color(0.6f, 0.6f, 0.6f, 1f);
    }
}

}