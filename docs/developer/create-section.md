# Create a Section

Build a section for the Virto Frontend storefront that shows selected products, and add it to a page in the designer.

![The finished block in the designer](../media/create-new-block/result.png)

!!! note
    Virto Frontend already contains the result of this tutorial: the **demo-product-list.vue** component, registered in **index.ts**, and the **__demo-product-list.json** descriptor. The storefront does not load a descriptor whose file name starts with `__`, so the block is not offered until you create **demo-product-list.json**.

## Create block descriptor

Every block starts with a descriptor: a JSON file that defines the block’s structure, behavior and settings. Descriptors live at **vc-frontend/blob/dev/client-app/plugins/builder-preview/schemas/sections/block-alias.json**. The file name is the block type. The storefront loads every descriptor in this folder, so the file needs no registration.

Name the block **demo-product-list** and create **demo-product-list.json**:

```json title="demo-product-list.json"
{
  "name": "Demo products list",
  "icon": "inventory_2",
  "displayField": "name",
  "settings": [
    {
      "id": "title",
      "label": "Title",
      "type": "string",
      "default": "Title for products"
    },
    {
      "id": "content",
      "label": "Promo text",
      "type": "markdown",
      "resultType": "markdown",
      "default": "Some text"
    }
  ]
}
```

The block has two settings so far. You add a product setting [later](#add-product-property-to-block).

## Add block to template descriptor

The storefront has several templates, and each one decides which blocks it offers. A template offers the sections listed in the **sections** array of its descriptor. A template descriptor without that array offers every section that has no `targetTemplates`, or names the template there.

The descriptor of content pages, **vc-frontend/blob/dev/client-app/plugins/builder-preview/schemas/theme/templates/page.json**, has no **sections** array, and the block has no `targetTemplates`, so every page offers it already.

To offer the block on the product template too, open **vc-frontend/blob/dev/client-app/plugins/builder-preview/schemas/theme/templates/product.json** and add the block to its **sections** array. In Site Builder this file overrides **schemas/templates/product.json**.

```json title="product.json"
{
  ...
  "sections": [
    ...
    "demo-product-list"
  ]
  ...
}
```

## Add block layout

The layout is the block's HTML structure and logic. The storefront is built on Vue.js, so the layout is a Vue component.

1. Create **vc-frontend/blob/dev/client-app/shared/static-content/components/demo-product-list.vue**. Its `model` prop gets the whole block with its settings:


    ```vue title="demo-product-list.vue"
    <template>
    <div class="pt-6 pb-16">
        <div class="w-full max-w-screen-2xl mx-auto px-5 md:px-12">
        <h2 class="text-2xl">{{ model.title }}</h2>
        <div class="text-lg">
            <VcMarkdownRender :src="model.content" class="text-gray-500"></VcMarkdownRender>
        </div>
        </div>
    </div>
    </template>

    <script setup lang="ts">
    defineProps({
    model: {
        type: Object,
        required: true,
    },
    });
    </script>
    ```

1. Register the block in **vc-frontend/blob/dev/client-app/shared/static-content/components/index.ts**. The key is the block type, the name of the descriptor file:

    ```ts title="index.ts"
    ...
    import DemoProductList from "./demo-product-list.vue";

    export const templateBlocks: { [key: string]: Component } = {
    ...
    "demo-product-list": DemoProductList,
    };
    ...
    ```

1. Make sure Site Builder is switched on in **vc-frontend/blob/dev/client-app/config/settings_data.json** ([Site Builder switch](schemas.md#site-builder-switch)):

    ```json title="settings_data.json"
    {
      "settings": {
        ...
        "site_builder_enabled": true,
        ...
      }
    }
    ```

1. Build the storefront:

    ```bash
    yarn run build
    ```

## Add block to page

The designer reads the sections from the storefront it previews. When the preview loads, the storefront sends its schemas to the designer, so the block is offered once the rebuilt theme runs in the store.

1. Create a **products-promo** page, as [Getting started](../editor/getting-started.md) describes.

1. Add your block to the page: click **Add section** and select **Demo products list**.

    ![Demo products list under Add section](../media/create-new-block/add-section.png)

The block shows in the preview, and its settings open on the right.

![The block on the page, with its settings](../media/create-new-block/block-added.png)

## Add product property to block

To show chosen products, give the block a product setting. Add it to the **settings** array of the descriptor:

```json
{
  ...
  "settings": [
    ...
    {
      "id": "products",
      "label": "Products",
      "type": "list",
      "default": [],
      "displayField": "product.name",
      "element": [
        {
          "id": "product",
          "label": "Product",
          "type": "select",
          "request": {
            "url": "/graphql",
            "method": "post",
            "body": {
              "operationName": null,
              "variables": {},
              "query": "{products(storeId:\"{{location.params.storeId}}\",cultureName:\"{{settings.cultureName}}\",currencyCode:\"USD\"){items{id,code,name,imgSrc,prices{currency,list{formattedAmount}}}}}"
            },
            "cacheable": true,
            "response": {
              "result": "data.products.items"
            },
            "label": "name"
          }
        }
      ]
    }
  ]
}
```

The query takes the store from `location.params.storeId` and the page's language from `settings.cultureName`: xAPI returns prices only for a language and a currency. See [Select](controls/select.md) for the other placeholders.

You can select products from the list. The request names no `value`, so the setting stores the whole product, which the layout below reads.

![Selecting a product](../media/create-new-block/select-product.png){: width="300" }

## Configure products list layout

To show the selected products, add this markup to the block layout:

```vue
<div class="flex flex-row justify-center space-x-4">
  <div v-for="item in model.products" :key="item.product?.id" :product="item">
    <div v-show="item.product" class="flex flex-col w-48">
      <VcImage
        :src="item.product.imgSrc"
        :alt="item.product.name"
        size-suffix="md"
        class="w-full h-full rounded object-cover object-center select-none space-x-4"
      />
      <div class="flex flex-row space-x-4">
        <div class="grow truncate">{{ item.product.name }}</div>
        <div class="whitespace-nowrap">{{ item.product.prices[0].list.formattedAmount }}</div>
      </div>
    </div>
  </div>
</div>
```

<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../schemas">← Schemas </a>
    <a href="../history">History on GitHub →</a>
</div>
