using UnityEngine;
using UnityEngine.UI;
using Il2CppInterop.Runtime;

public sealed partial class QaStep
{
    private IEnumerable<float> Guide()
    {
        const string button = "Canvas/MainMenuOn/VietnamGameGuidebookButton";
        if (!Press(button))
        {
            Gap("guide.access", "Кнопка справочника в главном меню недоступна. Страницы показаны диагностически.");
            var menu = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<StartMenuControlVietnam>(),false)
                .Select(o=>o.TryCast<StartMenuControlVietnam>()).First(m=>m)!;
            menu.GameGuideButton();
        }
        yield return .2f;
        var guide = GuidebookUI.Instance;
        Require(guide && guide.MainIndexPage, "Не найдены страницы справочника");
        var seen = new HashSet<int>();
        var pages = new Queue<GameObject>();
        pages.Enqueue(guide.MainIndexPage);
        while (pages.Count > 0)
        {
            var page = pages.Dequeue();
            if (!page || !seen.Add(page.GetInstanceID())) continue;
            guide.CloseAllIndexPages();
            page.SetActive(true);
            guide.lastPageOpened = page;
            string id = "guide.page" + seen.Count;
            yield return .04f;
            Inspect(id, true, page.transform);
            var index = page.GetComponent<GuidebookIndexPageUI>();
            if (index)
                foreach (var sub in index!.SubPages) if (sub) pages.Enqueue(sub);
            var text = page.GetComponent<GuidebookTextPageUI>();
            if (text)
                for (int i=1; i<text!.MainTexts.Count && text.MainTexts[i]; i++)
                {
                    text.PageDown();
                    yield return .04f;
                    Inspect(id+"."+i,true,page.transform);
                }
            page.SetActive(false);
        }
        Note("Страниц справочника " + seen.Count);
        UnityEngine.SceneManagement.SceneManager.LoadScene("StartMenu");
        yield return .25f;
    }
}
