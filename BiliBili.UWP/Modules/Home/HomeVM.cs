using BiliBili.UWP.Helper;
using BiliBili.UWP.Models;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Security.Cryptography.Core;
using Windows.Storage.Streams;
using Windows.Web.Http.Filters;
using Newtonsoft.Json;
using System.Collections.ObjectModel;
using Windows.UI.Xaml;
using System.ComponentModel;
using Windows.UI.Xaml.Media;
using Windows.UI;
using BiliBili.UWP.Api.Home;
using BiliBili.UWP.Api;

namespace BiliBili.UWP.Modules.Home
{
    public class HomeVM : IModules
    {
        readonly HomeAPI homeAPI;
        RecommendVM recommendVM;
        public ObservableCollection<HomeTabItem> Tabs { get; set; }
        public HomeVM()
        {
            homeAPI = new HomeAPI();
            recommendVM = new RecommendVM();
            Tabs = new ObservableCollection<HomeTabItem>() { 
                new HomeTabItem()
                {
                    name="推荐",
                    item=new RecommendVM()
                },
                new HomeTabItem()
                {
                    name="热门",
                    item=new HotVM()
                }
            };
        }

     

        /// <summary>
        /// 读取首页TAB信息
        /// </summary>
        /// <returns></returns>
        public async Task GetTab()
        {
            try
            {
                var result = await homeAPI.Tab().Request();
                if (!result.status)
                {
                    // 读不到远端 TAB 不是致命错误：内置的推荐/热门两个 tab 仍然可用
                    LogHelper.WriteLog("读取首页TAB失败：" + result.message, LogType.ERROR);
                    return;
                }
                // 不走 GetData<JObject>()：它内部吞掉反序列化异常返回 null，
                // 调用方再解引用就是一个无法定位的空引用。
                var json = result.GetJObject();
                if (json == null)
                {
                    var body = result.results ?? "";
                    LogHelper.WriteLog("读取首页TAB失败：响应无法解析 " +
                        body.Substring(0, Math.Min(300, body.Length)), LogType.ERROR);
                    return;
                }
                var code = -1;
                var codeToken = json["code"];
                if (codeToken != null && codeToken.Type == JTokenType.Integer)
                {
                    code = codeToken.Value<int>();
                }
                else if (codeToken != null)
                {
                    int.TryParse(codeToken.ToString(), out code);
                }
                if (code != 0)
                {
                    var message = json["message"];
                    Utils.ShowMessageToast("读取主页TAB失败:" + (message == null ? code.ToString() : message.ToString()));
                    return;
                }
                var data = json["data"] as JObject;
                var tabToken = data == null ? null : data["tab"];
                if (tabToken == null || tabToken.Type == JTokenType.Null)
                {
                    LogHelper.WriteLog("读取首页TAB失败：响应缺少 data.tab", LogType.ERROR);
                    return;
                }
                var tabs = JsonConvert.DeserializeObject<ObservableCollection<HomeTabItem>>(tabToken.ToString());
                if (tabs == null)
                {
                    return;
                }
                foreach (var item in tabs.Where(x => x.tab_id.ToInt32() != 0))
                {
                    item.item = new TopicVM();
                    Tabs.Add(item);
                }
            }
            catch (Exception ex)
            {
                // 远端 TAB 只是首页的附加项：读不出来就退回内置的推荐/热门，
                // 不再用 HandleError 弹「出现了一个错误」打断启动。
                LogHelper.WriteLog("读取首页TAB异常", LogType.ERROR, ex);
            }
        }
    }
    
    public class HomeTabItem
    {
        public IModules item { get; set; }
        public int id { get; set; }
        public string name { get; set; }
        public string tab_id { get; set; }
    }
    
  
  

  
}
