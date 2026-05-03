namespace Balls4.Backrooms
{
 partial class MainForm
 {
  private System.ComponentModel.IContainer components = null;
  private OpenTK.GLControl.GLControl glControl;

  protected override void Dispose(bool disposing)
  {
   if (disposing && components != null)
    components.Dispose();
   base.Dispose(disposing);
  }

  private void InitializeComponent()
  {
   this.glControl = new OpenTK.GLControl.GLControl(new OpenTK.GLControl.GLControlSettings
   {
    Profile = OpenTK.Windowing.Common.ContextProfile.Compatability,
    APIVersion = new Version(4, 6),
    Flags = OpenTK.Windowing.Common.ContextFlags.Default,
   });
   this.SuspendLayout();

   // glControl
   this.glControl.Dock = System.Windows.Forms.DockStyle.Fill;
   this.glControl.TabIndex = 0;
   this.glControl.Load += new System.EventHandler(this.OnGLControlLoad);
   this.glControl.Paint += new System.Windows.Forms.PaintEventHandler(this.OnGLControlPaint);
   this.glControl.Resize += new System.EventHandler(this.OnGLControlResize);

   // MainForm
   this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
   this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
   this.ClientSize = new System.Drawing.Size(1024, 720);
   this.Controls.Add(this.glControl);
   this.Name = "MainForm";

   this.ResumeLayout(false);
  }
 }
}
