# Markdown reference

Markdown marks formats with simple characters. Each section shows how to write something, and then how it looks.

## Headings

```markdown
# Heading 1
## Heading 2
###### Heading 6
```

There must be a space after the `#`.

## Text formats

| Write | Result |
| --- | --- |
| `**bold**` | **bold** |
| `*italic*` | *italic* |
| `~~strikethrough~~` | ~~strikethrough~~ |
| `` `inline code` `` | `inline code` |
| `<u>underline</u>` | <u>underline</u> |
| `==highlight==` | Turn it on under Preferences → Markdown |
| `H~2~O`, `x^2^` | Turn it on under Preferences → Markdown |

Leave an empty line between paragraphs. Two spaces or a backslash `\` at the end of a line break it within a paragraph.

A backslash shows a mark as it is: `\*` becomes \*.

## Links and images

```markdown
[Text of the link](https://example.com)
[Go to a heading](#lists)
![Description](picture.png)
<https://example.com>
```

[Go to “Lists”](#lists)

## Lists

```markdown
- Bullet list
  - An indent makes the next level
1. Ordered list
2. Second item
- [ ] To do
- [x] Done
```

- Bullet list
  - An indent makes the next level

1. Ordered list
2. Second item

- [ ] To do
- [x] Done

## Quotes and alerts

```markdown
> Quoted text

> [!NOTE]
> TIP, IMPORTANT, WARNING and CAUTION work, too
```

> Quoted text

> [!NOTE]
> TIP, IMPORTANT, WARNING and CAUTION work, too

Turn alerts on under Preferences → Markdown. Otherwise they look like other quotes.

## Tables

```markdown
| Name | Count | State |
| :--- | ---: | :---: |
| Apples | 12 | in stock |
```

| Name | Count | State |
| :--- | ---: | :---: |
| Apples | 12 | in stock |

The colons in the second row align a column to the left, to the right or in the center.

## Code blocks

Put three backticks before and after the code, and its language after the first ones:

~~~~markdown
```csharp
Console.WriteLine("Hello");
```
~~~~

```csharp
Console.WriteLine("Hello");
```

## Formulas

An inline formula like `$E = mc^2$` becomes $E = mc^2$. A block stands between `$$`:

```markdown
$$
\sum_{i=1}^{n} i = \frac{n(n+1)}{2}
$$
```

$$
\sum_{i=1}^{n} i = \frac{n(n+1)}{2}
$$

## Diagrams

A code block with the language `mermaid`, `flowchart`, `sequence`, `vega-lite` or `plantuml` becomes a diagram:

~~~~markdown
```mermaid
graph LR
  A[Start] --> B[End]
```
~~~~

```mermaid
graph LR
  A[Start] --> B[End]
```

## More

| Write | Result |
| --- | --- |
| `---` | On a line of its own: a horizontal rule |
| `[TOC]` | On a line of its own: the table of contents |
| `:smile:` | The emoji :smile: |
| `[^1]` and `[^1]: Text` | A footnote. Turn it on under Preferences → Markdown |
