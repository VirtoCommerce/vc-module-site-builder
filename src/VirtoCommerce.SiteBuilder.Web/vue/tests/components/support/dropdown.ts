import { defineComponent, h, type PropType, type VNode } from "vue";

type Item = { title?: string };

// As VcDropdown does: a pick runs the item, and closes the menu only when asked to with closeOnSelect; the open
// menu takes the focus, and whoever uses it puts the focus back.
export const VcDropdown = defineComponent({
  name: "VcDropdown",
  props: {
    modelValue: Boolean,
    items: { type: Array as PropType<Item[]>, default: () => [] },
    isItemDisabled: { type: Function as PropType<(item: Item) => boolean>, default: undefined },
    closeOnSelect: Boolean,
  },
  emits: ["update:modelValue", "item-click", "close"],
  setup(props, { emit, slots }) {
    const close = (reason: string) => {
      emit("update:modelValue", false);
      emit("close", reason);
    };
    const pick = (item: Item) => {
      if (props.isItemDisabled?.(item)) return;
      emit("item-click", item);
      if (props.closeOnSelect) close("action");
    };
    const row = (item: Item) =>
      h(
        "li",
        { role: "menuitem", "aria-disabled": props.isItemDisabled?.(item) || undefined, onClick: () => pick(item) },
        slots.item?.({ item }) ?? item.title,
      );
    const focus = (vnode: VNode) => (vnode.el as HTMLElement).focus();
    return () =>
      h("div", [
        slots.trigger?.({
          isActive: props.modelValue,
          toggle: () => (props.modelValue ? close("action") : emit("update:modelValue", true)),
          panelId: "menu-1",
        }),
        props.modelValue
          ? h(
              "ul",
              { id: "menu-1", role: "menu", tabindex: 0, onVnodeMounted: focus, onKeydown: (e: KeyboardEvent) => e.key === "Escape" && close("escape") },
              props.items.map(row),
            )
          : null,
      ]);
  },
});
