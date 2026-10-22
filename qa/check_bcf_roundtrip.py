#!/usr/bin/env python3
"""Проверка сохранения IFC-выделения, видимости, камер и структуры BCF 2.1.
Использование: py -3 qa\\check_bcf_roundtrip.py исходный_Renga.bcf повторный_Pilot.bcf
Скрипт работает только с локальными файлами; Python 3, без зависимостей.
"""
import math
import sys
import zipfile
import xml.etree.ElementTree as ET
from pathlib import Path


def tag(element):
    return element.tag.split('}')[-1]


def descendants(root, name):
    return [e for e in root.iter() if tag(e) == name]


def first(root, name):
    return next(iter(descendants(root, name)), None)


def number(root, name):
    el = first(root, name)
    return float(el.text) if el is not None and el.text is not None else None


def read_bcf(path):
    data = {}
    errors = []
    with zipfile.ZipFile(path) as z:
        for entry in z.namelist():
            if not entry.lower().endswith('/markup.bcf'):
                continue
            folder = entry.rsplit('/', 1)[0]
            markup = ET.fromstring(z.read(entry))
            topic = first(markup, 'Topic')
            if topic is None:
                errors.append(f'{folder}: нет Topic')
                continue
            guid = topic.get('Guid', '').lower()
            if not guid:
                errors.append(f'{folder}: нет Topic GUID')
                continue
            if folder.lower() != guid:
                errors.append(f'{guid}: имя каталога {folder!r} отличается от Topic GUID')
            viewpoint_name = next((e.text for e in descendants(markup, 'Viewpoint') if tag(e) == 'Viewpoint' and e.text and e.text.lower().endswith('.bcfv')), 'viewpoint.bcfv')
            vp_name = folder + '/' + viewpoint_name
            if vp_name not in z.namelist():
                errors.append(f'{guid}: отсутствует {vp_name}')
                continue
            vp = ET.fromstring(z.read(vp_name))
            components = first(vp, 'Components')
            selection = next((e for e in components if tag(e) == 'Selection'), None) if components is not None else None
            visibility = next((e for e in components if tag(e) == 'Visibility'), None) if components is not None else None
            exceptions = next((e for e in visibility if tag(e) == 'Exceptions'), None) if visibility is not None else None
            get_guids = lambda parent: sorted(set(e.get('IfcGuid', '') for e in parent if tag(e) == 'Component')) if parent is not None else []
            camera = first(vp, 'PerspectiveCamera')
            data[guid] = {
                'folder': folder,
                'selection': get_guids(selection),
                'hidden': get_guids(exceptions),
                'authoring_tools': sorted((e.get('IfcGuid', ''), (first(e, 'AuthoringToolId').text or ''))
                    for parent in (selection, exceptions) if parent is not None
                    for e in parent if tag(e) == 'Component' and first(e, 'AuthoringToolId') is not None),
                'default_visibility': visibility.get('DefaultVisibility', 'true').lower() if visibility is not None else 'true',
                'camera': camera_values(camera),
                'comments': [e.text or '' for comment in descendants(markup, 'Comment') for e in list(comment) if tag(e) == 'Comment'],
            }
    return data, errors


def camera_values(camera):
    if camera is None:
        return None
    out = []
    for item in ('CameraViewPoint', 'CameraDirection', 'CameraUpVector'):
        vector = next((e for e in camera if tag(e) == item), None)
        if vector is None:
            return None
        for dim in ('X', 'Y', 'Z'):
            out.append(number(vector, dim))
    out.append(number(camera, 'FieldOfView'))
    return out


def main():
    if len(sys.argv) != 3:
        print('Использование: py -3 qa\\check_bcf_roundtrip.py исходный_Renga.bcf повторный_Pilot.bcf')
        return 2
    original, old_errors = read_bcf(Path(sys.argv[1]))
    exported, errors = read_bcf(Path(sys.argv[2]))
    if old_errors:
        print('Предупреждения исходного архива:')
        for msg in old_errors:
            print(' -', msg)
    problems = list(errors)
    print(f'Исходный BCF: {len(original)} Topic; повторный экспорт: {len(exported)} Topic')
    for guid, expected in original.items():
        if guid not in exported:
            problems.append(f'{guid}: отсутствует в повторном экспорте')
            continue
        actual = exported[guid]
        for prop in ('selection', 'hidden', 'default_visibility', 'authoring_tools'):
            if expected[prop] != actual[prop]:
                problems.append(f'{guid}: {prop}: {expected[prop]} -> {actual[prop]}')
        a, b = expected['camera'], actual['camera']
        if (a is None) != (b is None):
            problems.append(f'{guid}: наличие PerspectiveCamera изменилось')
        elif a is not None and b is not None:
            if any(x is None or y is None or not math.isclose(x, y, rel_tol=0, abs_tol=1e-4)
                   for x, y in zip(a, b)):
                problems.append(f'{guid}: камера изменилась: {a} -> {b}')
        if any('BCF Topic GUID:' in c or 'BCF Viewpoint Metadata v1' in c
               or 'Описание из BCF:' in c for c in actual['comments']):
            problems.append(f'{guid}: служебные сообщения попали в BCF-комментарии')
    for guid in exported.keys() - original.keys():
        problems.append(f'{guid}: лишний Topic в повторном экспорте')
    if problems:
        print(f'НАЙДЕНЫ РАСХОЖДЕНИЯ: {len(problems)}')
        for p in problems:
            print(' -', p)
        return 1
    print('ПРОВЕРКА ПРОЙДЕНА: Topic GUID, папки, IFC Selection, Visibility, AuthoringToolId и PerspectiveCamera совпадают.')
    return 0


if __name__ == '__main__':
    sys.exit(main())
