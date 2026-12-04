// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using EMUI.Attributes;
using EMUI.Bridge;
using EMUI.Sample.Showcase;
using MelonLoader;

[assembly: MelonInfo(typeof(ShowcaseMod), "EMUI.Sample.Showcase", "0.4.0", "EMUI")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]

namespace EMUI.Sample.Showcase {
    public sealed class ShowcaseMod : MelonMod {
        private readonly ShowcaseSettings _settings = new ShowcaseSettings();

        public override void OnInitializeMelon() {
            for (int i = 1; i <= 1000; i++) _settings.Items.Add($"항목 {i}");
            _settings.RegisterWindow();
        }

        public override void OnDeinitializeMelon() => EmuiRegistry.Unregister(ShowcaseSettings.EmuiDescriptor.ModId);
    }

    [EmuiWindow("UI/showcase.emui", ModId = "com.example.showcase", DisplayName = "EMUI Showcase")]
    public partial class ShowcaseSettings {
        [EmuiBind("tgl_a", Persist = true)] public bool OptionA { get; set; } = true;
        [EmuiBind("sld_b", Persist = true)] public double ValueB { get; set; } = 50;
        [EmuiBind("dd_c", Persist = true)] public int Mode { get; set; }
        [EmuiBind("inp_d")] public string Note { get; set; } = "";
        [EmuiBind("lst_items")] public ItemList Items { get; set; } = new ItemList();

        [EmuiAction("btn_add")] private void AddItem() => Items.Add($"새 항목 {Items.Count + 1}");
        [EmuiAction("btn_clear")] private void ClearItems() => Items.Clear();
    }

    /// <summary>virtual_list 데이터 원본: 바뀌면 Changed를 알립니다.</summary>
    public sealed class ItemList : IEmuiListSource<Item> {
        private readonly List<Item> _items = new List<Item>();
        public int Count => _items.Count;
        public Item this[int index] => _items[index];
        public event Action? Changed;

        public void Add(string name) { _items.Add(new Item(this, name)); Changed?.Invoke(); }
        public void Remove(Item item) { if (_items.Remove(item)) Changed?.Invoke(); }
        public void Clear() { _items.Clear(); Changed?.Invoke(); }
    }

    /// <summary>템플릿 셀의 위젯 ID(it_name, it_on, it_del)로 값을 주고받는 항목.</summary>
    public sealed class Item : IEmuiListItem {
        private readonly ItemList _owner;
        public Item(ItemList owner, string name) { _owner = owner; Name = name; }
        public string Name { get; }
        public bool On { get; private set; }

        public object? Get(string id) => id switch { "it_name" => Name, "it_on" => On, _ => null };

        public bool Set(string id, object? value) {
            if (id == "it_on" && value is bool b) { On = b; return true; }
            return false;
        }

        public void Invoke(string id) { if (id == "it_del") _owner.Remove(this); }
    }
}
