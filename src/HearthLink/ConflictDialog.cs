using HearthLink.Core;

namespace HearthLink;
/// <summary>Asks what to do with one same-named file during a copy: Replace, Keep both or Skip, optionally for the rest of the transfer.</summary>
public sealed class ConflictDialog : Form
{
    public ConflictAnswer? Answer { get; private set; }
    readonly CheckBox all=new() {Name="ApplyToAll",Text="Do this for every same-named file in this transfer",AutoSize=true,Margin=new(0,6,0,12)};
    public ConflictDialog(ConflictQuestion question)
    {
        Text="HearthLink • File already exists"; Font=new("Segoe UI",10); Icon=Brand.AppIcon; BackColor=Brand.Canvas;
        FormBorderStyle=FormBorderStyle.FixedDialog; MinimizeBox=false; MaximizeBox=false; ShowInTaskbar=false;
        StartPosition=FormStartPosition.CenterParent; AutoSize=true; AutoSizeMode=AutoSizeMode.GrowAndShrink; Padding=new(20);
        string where=question.OnOtherPc?"in the destination folder on the other PC":"in the destination folder on this PC";
        string sizes="Existing: "+FilePane.SizeText(question.ExistingSize)+(question.IncomingSize>=0?" • Incoming: "+FilePane.SizeText(question.IncomingSize):"");
        var layout=new FlowLayoutPanel {FlowDirection=FlowDirection.TopDown,AutoSize=true,WrapContents=false,Dock=DockStyle.Fill};
        layout.Controls.Add(new Label {Text="“"+question.Name+"” already exists "+where+".",UseMnemonic=false,AutoSize=true,MaximumSize=new(520,0),Font=new("Segoe UI",11,FontStyle.Bold),ForeColor=Brand.Ink});
        layout.Controls.Add(new Label {Text=sizes,AutoSize=true,ForeColor=Brand.Muted,Margin=new(0,6,0,6)});
        layout.Controls.Add(all);
        var buttons=new FlowLayoutPanel {AutoSize=true,WrapContents=false,Margin=new(0)};
        Button Choice(string label,string name,FileConflict? choice,bool primary=false)
        {
            var button=Brand.Style(new Button {Text=label,Name=name,AutoSize=true,Margin=new(0,0,8,0)},primary);
            button.Click+=(_,_)=> {Answer=choice is {} c?new ConflictAnswer(c,all.Checked):null; DialogResult=choice==null?DialogResult.Cancel:DialogResult.OK; Close();};
            buttons.Controls.Add(button); return button;
        }
        var keep=Choice("Keep both","KeepBoth",FileConflict.KeepBoth,true);
        Choice("Replace","Replace",FileConflict.Replace);
        Choice("Skip","Skip",FileConflict.Skip);
        CancelButton=Choice("Cancel transfer","CancelTransfer",null);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        // Keep both loses nothing, so Enter picks it.
        AcceptButton=keep; ActiveControl=keep;
    }
    /// <summary>Shows the question over <paramref name="owner"/>; null when the user cancels the transfer.</summary>
    public static ConflictAnswer? Show(IWin32Window? owner,ConflictQuestion question)
    {
        using var dialog=new ConflictDialog(question);
        dialog.ShowDialog(owner);
        return dialog.Answer;
    }
}
