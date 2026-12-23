// 짧은 메뉴·버튼 글자는 번역 모델이 뜻을 거꾸로 옮길 때가 있어 정해진 말로 바꾼다.
// 한 줄 형식: 한국어 = 원문 | 원문 | ...
using System;
using System.Collections.Generic;

static class MenuWords
{
    const string Data = @"
다른 이름으로 저장 = save as | 名前を付けて保存 | 另存为 | 另存為
저장 = save | 保存 | 儲存 | セーブ
저장 안 함 = don't save | do not save | 保存しない | 不保存
모두 저장 = save all | すべて保存 | 全部保存
열기 = open | 開く | 打开 | 開啟
파일 열기 = open file | ファイルを開く | 打开文件
새로 만들기 = new | 新規作成 | 新建
새 파일 = new file | 新規ファイル | 新建文件
새 창 = new window | 新しいウィンドウ | 新建窗口
새 탭 = new tab | 新しいタブ | 新建标签页
닫기 = close | 閉じる | 关闭 | 關閉
탭 닫기 = close tab | タブを閉じる | 关闭标签页
끝내기 = exit | quit | 終了 | 退出
실행 취소 = undo | 元に戻す | 撤销 | 復原
다시 실행 = redo | やり直し | やり直す | 重做
잘라내기 = cut | 切り取り | 剪切 | 剪下
복사 = copy | コピー | 复制 | 複製
붙여넣기 = paste | 貼り付け | 粘贴 | 貼上
삭제 = delete | 削除 | 删除 | 刪除
제거 = remove | uninstall | アンインストール | 移除 | 卸载
모두 선택 = select all | すべて選択 | 全选 | 全選
찾기 = find | 検索 | 查找
검색 = search | 搜索 | 搜尋
바꾸기 = replace | 置換 | 替换
취소 = cancel | キャンセル | 取消
확인 = ok | okay | 确定 | 確定 | 確認
적용 = apply | 適用 | 应用
예 = yes | はい | 是
아니요 = no | いいえ | 否
다음 = next | 次へ | 下一步
뒤로 = back | 戻る | 返回
이전 = previous | 前へ | 上一步
계속 = continue | 続ける | 続行 | 继续 | 繼續
건너뛰기 = skip | スキップ | 跳过
다시 시도 = retry | try again | 再試行 | 重试 | 重試
새로 고침 = refresh | reload | 更新 | 刷新
설정 = settings | preferences | options | 設定 | 设置
도움말 = help | ヘルプ | 帮助 | 幫助
정보 = about | バージョン情報 | 关于
파일 = file | ファイル | 文件
편집 = edit | 編集 | 编辑
보기 = view | 表示 | 查看
도구 = tools | ツール | 工具
창 = window | ウィンドウ | 窗口
홈 = home | ホーム | 主页 | 首页
속성 = properties | プロパティ | 属性
인쇄 = print | 印刷 | 打印 | 列印
인쇄 미리보기 = print preview | 印刷プレビュー | 打印预览
내보내기 = export | エクスポート | 导出
가져오기 = import | インポート | 导入
다운로드 = download | ダウンロード | 下载 | 下載
업로드 = upload | アップロード | 上传
업데이트 = update | アップデート
설치 = install | インストール | 安装
다시 시작 = restart | reboot | 再起動 | 重启 | 重新启动
시작 = start | スタート | 開始 | 开始
중지 = stop | 停止
일시 중지 = pause | 一時停止 | 暂停
재생 = play | 再生 | 播放
이어하기 = resume | 再開 | 恢复
음소거 = mute | ミュート | 静音
음소거 해제 = unmute | ミュート解除 | 取消静音
로그인 = log in | login | sign in | ログイン | サインイン | 登录 | 登入
로그아웃 = log out | logout | sign out | ログアウト | サインアウト | 退出登录
회원가입 = sign up | register | 新規登録 | 注册
공유 = share | 共有 | 分享
보내기 = send | 送信 | 发送
답장 = reply | 返信 | 回复
이름 바꾸기 = rename | 名前の変更 | 重命名
사용 = enable | enabled | on | 有効 | 启用
사용 안 함 = disable | disabled | off | 無効 | 禁用
기본값 = default | デフォルト | 默认
초기화 = reset | リセット | 重置
지우기 = clear | クリア | 清除
추가 = add | 追加 | 添加
만들기 = create | 作成 | 创建
최소화 = minimize | 最小化
최대화 = maximize | 最大化
전체 화면 = full screen | fullscreen | 全画面表示 | 全屏
확대 = zoom in | 拡大 | 放大
축소 = zoom out | 縮小 | 缩小
언어 = language | 言語 | 语言
알림 = notifications | 通知
출입금지 = 出入禁止 | 立入禁止 | no entry
비상구 = 非常口 | emergency exit | 紧急出口
출구 = 出口
입구 = 入口 | entrance
주의 = 注意 | caution
";
    static readonly Dictionary<string, string> map = Build();

    static Dictionary<string, string> Build()
    {
        var m = new Dictionary<string, string>();
        foreach (var line in Data.Split('\n'))
        {
            var kv = line.Split('=');
            if (kv.Length != 2) continue;
            foreach (var w in kv[1].Split('|')) m[Key(w)] = kv[0].Trim();
        }
        return m;
    }

    static string Key(string s) { return s.Trim().TrimEnd('.', '…', ':', '：').Trim().Replace('’', '\'').ToLowerInvariant(); }

    public static string Find(string text)
    {
        string r;
        return text.Length <= 30 && map.TryGetValue(Key(text), out r) ? r : null;
    }
}
