"""检查仓库 HTML 的显式嵌套、唯一 ID 和本地链接；只使用 Python 标准库。"""
import argparse
import json
from collections import Counter
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import unquote, urlsplit

VOID = {'area', 'base', 'br', 'col', 'embed', 'hr', 'img', 'input', 'link', 'meta', 'param', 'source', 'track', 'wbr'}


class Document(HTMLParser):
    def __init__(self, path):
        super().__init__(convert_charrefs=True)
        self.path, self.ids, self.links, self.stack = path, [], [], []

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if 'id' in attrs:
            self.ids.append(attrs['id'])
        if tag == 'a' and 'href' in attrs:
            self.links.append(attrs['href'])
        if tag not in VOID:
            self.stack.append(tag)

    def handle_endtag(self, tag):
        if not self.stack or self.stack[-1] != tag:
            raise ValueError(f'{self.path}:{self.getpos()[0]}：结束标签 {tag} 与当前嵌套 {self.stack[-3:]} 不符')
        self.stack.pop()

    def handle_startendtag(self, tag, attrs):
        self.handle_starttag(tag, attrs)
        if tag not in VOID:
            self.handle_endtag(tag)


def read_document(path):
    document = Document(path)
    document.feed(path.read_text(encoding='utf-8-sig'))
    document.close()
    if document.stack:
        raise ValueError(f'{path}：存在未关闭标签 {document.stack}')
    duplicates = [name for name, count in Counter(document.ids).items() if count > 1]
    if duplicates:
        raise ValueError(f'{path}：重复 ID {duplicates}')
    return document


def check(root, paths):
    documents = {path: read_document(path) for path in paths}
    links = 0
    for path, document in list(documents.items()):
        for link in document.links:
            url = urlsplit(link)
            if url.scheme or url.netloc:
                continue
            target = (path.parent / unquote(url.path)).resolve() if url.path else path
            if not target.is_relative_to(root) or not target.is_file():
                raise ValueError(f'{path}：本地链接缺失或越出仓库：{link}')
            if url.fragment and target.suffix.lower() in {'.html', '.htm'}:
                if target not in documents:
                    documents[target] = read_document(target)
                if unquote(url.fragment) not in documents[target].ids:
                    raise ValueError(f'{path}：本地锚点缺失：{link}')
            links += 1
    return {'files': len(paths), 'localLinks': links, 'status': 'Passed'}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, required=True)
    parser.add_argument('files', nargs='*', type=Path)
    args = parser.parse_args()
    root = args.root.resolve()
    paths = [path.resolve() for path in args.files] if args.files else sorted((root / 'docs').rglob('*.html'))
    try:
        print(json.dumps(check(root, paths), ensure_ascii=False))
    except (ValueError, OSError) as error:
        parser.exit(1, f'{error}\n')
