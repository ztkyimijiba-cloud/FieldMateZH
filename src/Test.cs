using System;
using System.Reflection;
using System.Resources;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Globalization;
using System.Drawing;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
class Test {
 static StreamWriter log;
 static string dir=AppDomain.CurrentDomain.BaseDirectory;
 static string program=Path.GetFullPath(Path.Combine(dir,"..","ProgramR3"));
 static string active=Path.Combine(program,"zh");
 static CultureInfo zh=CultureInfo.GetCultureInfo("zh-CN"), en=CultureInfo.GetCultureInfo("en-US");
 static void Must(bool ok,string msg) {if(!ok)throw new Exception(msg);}
 static void Refuse(Action a,string name) {
   try{a();}catch(TargetInvocationException e){log.WriteLine("PASS "+name+" / "+e.InnerException.Message.Split('\n')[0]);return;}
   throw new Exception("Not blocked: "+name);
 }
 static void Capture(Form form,string name){
   foreach(Control item in form.Controls){var hwnd=item.Handle;}
   using(var bmp=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bmp,new Rectangle(0,0,bmp.Width,bmp.Height));bmp.Save(Path.Combine(dir,name+".png"));}
 }
 static string Placeholders(string v){return string.Join(";", Regex.Matches(v,@"\{[^}]*\}").Cast<Match>().Select(m=>m.Value).OrderBy(x=>x));}
 static void CheckStrings(){
    int count=0,keep=0;
    foreach(var name in new[]{"FM.Resource","Yokogawa.IA.Function.LoopTest.Res","Yokogawa.IA.Function.ZeroAdjust.Resources"}){
      var lib=Assembly.LoadFrom(Path.Combine(program,name+".dll"));
      string baseName=name+".Properties.Resources";
      var rm=new ResourceManager(baseName,lib);
      var satellite=lib.GetSatelliteAssembly(CultureInfo.GetCultureInfo("zh"));
      Must(satellite.GetTypes().Length==0 && satellite.GetManifestResourceNames().Length==1,"Code in satellite");
      using(var orig=new ResourceReader(lib.GetManifestResourceStream(baseName+".resources")))
      using(var trans=new ResourceReader(satellite.GetManifestResourceStream(baseName+".zh.resources"))){
        var dict=new Dictionary<string,string>();
        foreach(DictionaryEntry pair in trans)dict.Add((string)pair.Key,(string)pair.Value);
        var iterator=orig.GetEnumerator();
        while(iterator.MoveNext()){
          string k=(string)iterator.Key,t;
          byte[] raw;
          orig.GetResourceData(k,out t,out raw); if(t!="ResourceTypeCode.String")continue;
          string v=(string)iterator.Value;
          Must(v==rm.GetString(k,en), "English "+k);
          string target;
          if(dict.TryGetValue(k,out target)){
             Must(Placeholders(v)==Placeholders(target),"Format "+k);
             Must(target==rm.GetString(k,zh) && target==rm.GetString(k),"Chinese "+k+" got "+rm.GetString(k));
             Must(!k.StartsWith("HIST_")&&!k.EndsWith("ConfigurationXML")&&!v.StartsWith("<?xml"),"Not UI "+k);
             count++;
          }else{ Must(v==rm.GetString(k,zh),"Fallback "+k);keep++; }
        }
        log.WriteLine("PASS "+name+" / "+dict.Count+" strings, no code");
      }
      if(name=="FM.Resource"){
        var res=lib.GetType("FM.Resource.Properties.Resources");
        foreach(string k in new[]{"Common_Login","Common_FileMenu","Common_Menu_Options","Common_Parity","Common_Logout","Common_AvailableDevInfoCount","Msg_ZeroAdjComplete"}){
          string s=(string)res.GetProperty(k, BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static).GetValue(null,null);
          Must(s==rm.GetString(k,zh),k);
          log.WriteLine(k+" = "+s);
        }
        Must(rm.GetString("Common_InputLoopCheck",en)=="Input Loop Check","Lookup key");
      }
    }
    Must(count==910 && keep==158,"Counts "+count+" / "+keep);
    log.WriteLine("PASS "+count+" translated, "+keep+" unchanged / 1068 en-US values unchanged");
 }
 [STAThread] static int Main(){
 using(log=new StreamWriter(Path.Combine(dir,"result.txt"),false,Encoding.UTF8)){
 try{
    Must(Regex.IsMatch(Path.GetFullPath(dir),@"\\work\\test-[0-9a-f]{32}\\FieldMateZH\\$"),"Invalid test path");
    Application.EnableVisualStyles();
    Application.SetCompatibleTextRenderingDefault(false);
    log.WriteLine("x86 = "+(!Environment.Is64BitProcess)+" UI = "+CultureInfo.CurrentUICulture.Name);
    var a=Assembly.LoadFrom(Path.Combine(dir,"FieldMate中文插件.exe"));
    var type=a.GetType("Installer");var obj=Activator.CreateInstance(type,true);
    Func<string,object[],object> call=(m,p)=>type.GetMethod(m,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(obj,p);
    Action<bool> change=b=>call("Switch",new object[]{b});
    var form=(Form)Activator.CreateInstance(a.GetType("Manager"),true);
    form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-25000,-25000);form.Show();form.Show();Application.DoEvents();
    Action<string> capture=n=>{form.GetType().GetMethod("Inspect",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,null); Capture(form,n);};
    capture("off");
    call("VerifyVersion",null);
    Must(!(bool)call("Installed",null),"Init");
    if(System.Diagnostics.Process.GetProcessesByName("FMFieldMate").Length!=0){
      try{
        change(true);
        throw new Exception("Expected the running process to block installation");
      }catch(TargetInvocationException ex){
        Must(ex.InnerException.Message.Contains("请先正常退出 FieldMate"),"Unexpected error: "+ex.InnerException.Message);
        Must(!Directory.Exists(active),"Process guard modified the test directory");
        log.WriteLine("PASS running process guard / SKIP lifecycle tests while FieldMate is running");
      }
      // Prepare only the isolated fixture for read-only ResourceManager checks.
      Directory.CreateDirectory(active);
      foreach(string module in new[]{"FM.Resource","Yokogawa.IA.Function.LoopTest.Res","Yokogawa.IA.Function.ZeroAdjust.Resources"}){
        string file=module+".resources.dll";
        using(var input=a.GetManifestResourceStream(file))
        using(var output=new FileStream(Path.Combine(active,file),FileMode.CreateNew))input.CopyTo(output);
      }
      Must((bool)call("Installed",null),"Fixture validation failed");
      CheckStrings();
      form.Dispose();
      log.WriteLine("PASS resource checks only"); return 0;
    }
    string vendor=Path.Combine(program,"FM.Resource.dll");
    File.Move(vendor,vendor+".orig");
    File.WriteAllText(vendor,"wrong version");
    Refuse(()=>change(true),"changed base");
    File.Delete(vendor);File.Move(vendor+".orig",vendor);
    Directory.CreateDirectory(active);
    string foreign=Path.Combine(active,"foreign.dat");
    File.WriteAllText(foreign,"retain");
    Refuse(()=>change(true),"existing folder");
    Must(File.ReadAllText(foreign)=="retain","Foreign altered");
    File.Delete(foreign);Directory.Delete(active);
    change(true);capture("on");
    Must((bool)call("Installed",null),"Enable");
    Refuse(()=>change(true),"duplicate enable");
    File.WriteAllText(foreign,"retain");
    Refuse(()=>change(false),"foreign file");
    File.Delete(foreign);
    string pack=Path.Combine(active,"FM.Resource.resources.dll");
    byte[] bytes=File.ReadAllBytes(pack);
    File.AppendAllText(pack,"tamper");
    Refuse(()=>change(false),"modified satellite");
    File.WriteAllBytes(pack,bytes);
    File.Move(vendor,vendor+".orig");
    change(false);
    Must(!Directory.Exists(active),"Rollback after upgrade");
    log.WriteLine("PASS rollback after missing base");
    File.Move(vendor+".orig",vendor);
    change(true);change(false);change(true);
    call("VerifyVersion",null);
    log.WriteLine("PASS repeat enable/restore");
    CheckStrings();
    form.Dispose();
    log.WriteLine("PASS"); return 0;
 }catch(Exception e){log.WriteLine(e);return 1;}
 }}
}
