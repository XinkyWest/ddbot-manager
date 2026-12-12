using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    internal static partial class RegressionTests
    {
        private static void RunAvatarTests()
        {
            Run("AUTO-AVATAR-001", "标题栏四种形象可切换并记住选择", AvatarChoices);
        }
        private static void AvatarChoices()
        {
            PrepareUi("avatar-controls");
            using (var form = new MainForm(true))
            {
                var pic = UiTree(form).OfType<PictureBox>().SingleOrDefault(c => c.Name == "TitleAvatar");
                var button = UiTree(form).OfType<Button>().SingleOrDefault(c => c.Name == "ChangeAvatar");
                Assert(pic != null && button != null, "缺少左上角头像或更换按钮");
                Assert(pic.Image != null && (string)pic.Tag == "04-normal", "默认应显示04正常形态");
                var menu = button.ContextMenuStrip;
                Assert(menu != null && menu.Items.Count == 4, "应有两款各两种形态");
                foreach (ToolStripMenuItem item in menu.Items)
                {
                    item.PerformClick();
                    Assert((string)pic.Tag == (string)item.Tag && pic.Image != null, "菜单选择未应用头像");
                    Assert(G.CfgGet("AvatarStyle") == (string)item.Tag, "未保存形象选项");
                    Assert(menu.Items.Cast<ToolStripMenuItem>().Count(i => i.Checked) == 1, "当前形象勾选必须唯一");
                }
                Assert(Util.ReadIni() && G.CfgGet("AvatarStyle") == "06-night", "重读配置应保留睡眠形态");
                foreach (Size size in new[] { new Size(940, 680), new Size(1280, 820) })
                {
                    form.ClientSize = size; form.PerformLayout();
                    Assert(pic.Parent.ClientRectangle.Contains(pic.Bounds) && button.Parent.ClientRectangle.Contains(button.Bounds), "标题栏控件越界");
                    Assert(!pic.Bounds.IntersectsWith(button.Bounds), "头像与按钮重叠");
                    foreach (Control c in pic.Parent.Controls)
                        if (c != button && c.Visible) Assert(!button.Bounds.IntersectsWith(c.Bounds), "更换按钮遮挡标题栏控件: " + c.Text);
                }
                form.StartPosition = FormStartPosition.Manual; form.Location = new Point(80, 80); form.TopMost = true;
                form.Show(); form.Refresh(); Application.DoEvents(); System.Threading.Thread.Sleep(300);
                using (var header = new Bitmap(pic.Parent.Width, pic.Parent.Height))
                {
                    pic.Parent.DrawToBitmap(header, new Rectangle(Point.Empty, header.Size));
                    header.Save(Path.Combine(root, "avatar-titlebar-controls.png"));
                }
                using (var bmp = new Bitmap(form.ClientSize.Width, 48))
                {
                    try
                    {
                        using (var graphics = Graphics.FromImage(bmp)) graphics.CopyFromScreen(form.PointToScreen(Point.Empty), Point.Empty, bmp.Size);
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        pic.Parent.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
                    }
                    bmp.Save(Path.Combine(root, "avatar-titlebar.png"));
                }
                form.Hide();
            }
            G.CfgSet("AvatarStyle", "invalid");
            using (var form = new MainForm(true))
                Assert((string)UiTree(form).Single(c => c.Name == "TitleAvatar").Tag == "04-normal", "非法选项应回落默认头像");
            G.UiForm = null;
        }
    }
}
