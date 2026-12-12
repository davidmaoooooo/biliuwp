using BiliBili.UWP.Helper;
using BiliBili.UWP.Models;
using BiliBili.UWP.Pages;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Data;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Windows.Data.Xml.Dom;
using System.Net;
using Windows.UI.Notifications;
using System.Collections.ObjectModel;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using Windows.UI;
using BiliBili.UWP.Pages.FindMore;
using System.ComponentModel;
using Windows.UI.Xaml.Markup;
using Windows.UI.Xaml.Documents;
using BiliBili.UWP.Controls;
// “空白页”项模板在 http://go.microsoft.com/fwlink/?LinkId=234238 上有介绍

namespace BiliBili.UWP.Views
{
    /// <summary>
    /// 可用于自身或导航至 Frame 内部的空白页。
    /// </summary>
    public sealed partial class AttentionPage : Page
    {
        public AttentionPage()
        {
            this.InitializeComponent();
            //dynamicItemDataTemplateSelector.resource = this.Resources;
            //photoItemDataTemplateSelector.resource = this.Resources;
            this.NavigationCacheMode = NavigationCacheMode.Enabled;
        }
        protected async override void OnNavigatedTo(NavigationEventArgs e)
        {
            if (SettingHelper.Get_RefreshButton() && SettingHelper.IsPc())
            {
                b_btn_Refresh.Visibility = Visibility.Visible;
            }
            else
            {
                b_btn_Refresh.Visibility = Visibility.Collapsed;
            }

            if (e.NavigationMode == NavigationMode.New)
            {
                await Task.Delay(200);
                MessageCenter.Logined += MessageCenter_Logined;
                if (!UserManage.IsLogin())
                {
                    DT_noLogin.Visibility = Visibility.Visible;
                    pivot.Visibility = Visibility.Collapsed;
                    b_btn_Refresh.Visibility = Visibility.Collapsed;
                }
                else
                {
                    pivot.Visibility = Visibility.Visible;
                    DT_noLogin.Visibility = Visibility.Collapsed;
                    if (ls_video.Count() == 0)
                    {
                        GetDynamicVideos();
                    }

                }
            }

        }
        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            MessageCenter.Logined -= MessageCenter_Logined;
        }
        private void MessageCenter_Logined()
        {
            if (UserManage.IsLogin())
            {
                DT_noLogin.Visibility = Visibility.Collapsed;
                pivot.Visibility = Visibility.Visible;

                GetDynamicVideos();
            }
        }
        // 关注动态（综合/视频）改走 web 聚合流 x/polymer/web-dynamic/v1/feed/all：
        // 旧的 dynamic_svr/v1/dynamic_svr/dynamic_history 已经下线（HTTP 404），
        // dynamic_new 只能取第一页，所以翻页必须换成聚合流的 data.offset。
        // 聚合流的 items 由 PolymerDynamicFeed 还原成旧 cards 结构，渲染层不用改。
        readonly Api.User.DynamicAPI _feedApi = new Api.User.DynamicAPI();
        string _videoOffset = null;
        bool _videoHasMore = true;
        readonly HashSet<long> _videoSeen = new HashSet<long>();
        string _dynamicOffset = null;
        bool _dynamicHasMore = true;
        readonly HashSet<long> _dynamicSeen = new HashSet<long>();
        bool _Loading = false;
        bool _loadDynamic = false;

        private async void GetDynamicVideos()
        {
            await LoadAttentionFeed(true, false);
        }

        private async void GetDynamic()
        {
            await LoadAttentionFeed(false, false);
        }

        private async Task LoadAttentionFeed(bool video, bool loadMore)
        {
            if (video ? _Loading : _loadDynamic)
            {
                return;
            }
            var offset = video ? _videoOffset : _dynamicOffset;
            var hasMore = video ? _videoHasMore : _dynamicHasMore;
            if (loadMore && (!hasMore || string.IsNullOrEmpty(offset)))
            {
                return;
            }
            if (!loadMore)
            {
                offset = null;
                if (video)
                {
                    _videoOffset = null;
                    _videoHasMore = true;
                    _videoSeen.Clear();
                    ls_video.ClearData();
                    ls_video.ShowLoadMoreButton();
                }
                else
                {
                    _dynamicOffset = null;
                    _dynamicHasMore = true;
                    _dynamicSeen.Clear();
                    ls_dynamic.ClearData();
                    ls_dynamic.ShowLoadMoreButton();
                }
            }
            try
            {
                if (video)
                {
                    _Loading = true;
                }
                else
                {
                    _loadDynamic = true;
                }
                pr_Load.Visibility = Visibility.Visible;
                var type = video ? BiliBili.UWP.Modules.PolymerDynamicFeed.Video : BiliBili.UWP.Modules.PolymerDynamicFeed.All;
                var result = await BiliBili.UWP.Api.ApiUtils.Request(_feedApi.AttentionFeed(type, offset));
                if (!result.status)
                {
                    Utils.ShowMessageToast("动态加载失败：" + result.message, 3000);
                    return;
                }
                if (string.IsNullOrEmpty(result.results))
                {
                    Utils.ShowMessageToast("动态加载失败：响应为空", 3000);
                    return;
                }
                var json = JObject.Parse(result.results);
                var code = json["code"] == null ? -1 : json["code"].Value<int>();
                if (code != 0)
                {
                    Utils.ShowMessageToast(json["message"] == null ? "动态加载失败" : json["message"].ToString(), 3000);
                    return;
                }
                var page = BiliBili.UWP.Modules.PolymerDynamicFeed.ParsePage(json["data"] as JObject);
                var seen = video ? _videoSeen : _dynamicSeen;
                var models = new ObservableCollection<DynamicCardsModel>();
                foreach (var card in page.Cards)
                {
                    var model = card.ToObject<DynamicCardsModel>();
                    if (model == null || model.desc == null)
                    {
                        continue;
                    }
                    // 聚合流翻页时会有重叠条目，按 dynamic_id 去重
                    if (model.desc.dynamic_id != 0 && !seen.Add(model.desc.dynamic_id))
                    {
                        continue;
                    }
                    models.Add(model);
                }
                if (models.Count > 0)
                {
                    if (video)
                    {
                        ls_video.LoadData(models);
                    }
                    else
                    {
                        ls_dynamic.LoadData(models);
                    }
                }
                if (video)
                {
                    _videoOffset = page.Offset;
                    _videoHasMore = page.HasMore;
                    if (!_videoHasMore)
                    {
                        ls_video.HideLoadMoreButton();
                    }
                }
                else
                {
                    _dynamicOffset = page.Offset;
                    _dynamicHasMore = page.HasMore;
                    if (!_dynamicHasMore)
                    {
                        ls_dynamic.HideLoadMoreButton();
                    }
                }
            }
            catch (Exception ex)
            {
                if (ex.HResult == -2147012867 || ex.HResult == -2147012889)
                {
                    Utils.ShowMessageToast("无法连接服务器，请检查你的网络连接", 3000);
                }
                else
                {
                    Utils.ShowMessageToast(video ? "视频动态加载错误" : "读取综合动态失败", 3000);
                    Helper.LogHelper.WriteLog("关注动态加载失败", Helper.LogType.ERROR, ex);
                }
            }
            finally
            {
                if (video)
                {
                    _Loading = false;
                }
                else
                {
                    _loadDynamic = false;
                }
                pr_Load.Visibility = Visibility.Collapsed;
            }
        }

        private async void User_Login_Click(object sender, RoutedEventArgs e)
        {
            LoginDialog loginDialog = new LoginDialog();
            await loginDialog.ShowAsync();
            //MessageCenter.SendNavigateTo(NavigateMode.Info, typeof(LoginPage));
        }

        private void b_btn_Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (pivot.SelectedIndex == 0)
            {
                ls_video.ClearData();
                GetDynamicVideos();
            }
            if (pivot.SelectedIndex == 1)
            {
                ls_dynamic.ClearData();
                GetDynamic();
            }
            if (pivot.SelectedIndex == 2)
            {
                ls_hot.ClearData();
                GetHot();
            }
        }

        private void pivot_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (pivot.SelectedIndex == 1 && ls_dynamic.Count() == 0)
            {
                GetDynamic();
            }
            if (pivot.SelectedIndex == 2 & ls_hot.Count() == 0)
            {
                GetHot();
            }
        }

        int _pageHot = 1;
        bool _loadHot = false;
        private async void GetHot()
        {
            try
            {
                pr_Load.Visibility = Visibility.Visible;
                _loadHot = true;

                string url = string.Format("https://api.vc.bilibili.com/dynamic_svr/v1/dynamic_svr/recommend?_device=android&access_key={0}&appkey={1}&build=5250000&mobi_app=android&page={2}&platform=android&qn=32&src=bilih5&ts={3}&uid={4}",
                ApiHelper.access_key, ApiHelper.AndroidKey.Appkey, _pageHot, ApiHelper.GetTimeSpan_2, ApiHelper.GetUserId());
                url += "&sign=" + ApiHelper.GetSign(url);
                string results = await WebClientClass.GetResultsUTF8Encode(new Uri(url));


                results = results.Replace("default", "_default");
                DynamicModel dynamicModel = JsonConvert.DeserializeObject<DynamicModel>(results);
                if (dynamicModel.code == 0)
                {
                    ObservableCollection<DynamicCardsModel> cards = new ObservableCollection<DynamicCardsModel>();
                    foreach (var item in dynamicModel.data.cards)
                    {
                        if (item.desc.type != 32)
                        {
                            cards.Add(item);
                        }
                    }

                    ls_hot.LoadData(cards, _pageHot == 1);

                    _pageHot++;
                }
                else
                {
                    Utils.ShowMessageToast(dynamicModel.msg);
                }
            }
            catch (Exception)
            {

                Utils.ShowMessageToast("读取热门动态失败");
            }
            finally
            {
                _loadHot = false;
                pr_Load.Visibility = Visibility.Collapsed;
            }
        }
        private async void btn_sendDynamic_Click(object sender, RoutedEventArgs e)
        {
            RepostDialog repostDialog = new RepostDialog();
            await repostDialog.ShowAsync();
            if (repostDialog.SendState)
            {
                ls_dynamic.ClearData();
                GetDynamic();
            }
        }

        private void DynamicControls_Refresh(object sender, EventArgs e)
        {
            ls_dynamic.ClearData();
            GetDynamic();
        }

        private async void DynamicControls_LoadMore(object sender, string e)
        {
            if (_loadDynamic)
            {
                return;
            }
            await LoadAttentionFeed(false, true);
        }

        private void ls_hot_Refresh(object sender, EventArgs e)
        {
            ls_hot.ClearData();
            GetHot();
        }

        private void ls_hot_LoadMore(object sender, string e)
        {
            if (_loadHot)
            {
                return;
            }
            GetHot();
        }

        private async void ls_video_Refresh(object sender, EventArgs e)
        {
            await LoadAttentionFeed(true, false);
        }

        private async void ls_video_LoadMore(object sender, string e)
        {
            if (_Loading)
            {
                return;
            }
            await LoadAttentionFeed(true, true);
        }
    }


  

}
