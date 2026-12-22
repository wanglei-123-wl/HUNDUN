"""Own, archive and retire local hot-update tasks on the F: workbench."""
from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import re
import sys
from uuid import uuid4

from release_common import (
    copy_verified, digest, file_hash, hex_id, inside, json_bytes, plain,
    read_json, require, timestamp, tree_files, write_json,
)

WORKBENCH = Path('F:/齐道工作台')
TASK_NAME = re.compile(r'hotupdate-[0-9a-f]{32}')


def roots():
    root = plain(WORKBENCH)
    result = tuple(plain(root / name) for name in ('活动任务', '发布留存', '可清空'))
    require(all(path.is_dir() for path in result), 'The workbench directories must already exist.')
    return result


def read_task(directory):
    active, _, _ = roots()
    directory = plain(directory)
    require(directory.parent == active and TASK_NAME.fullmatch(directory.name),
            'Use a dedicated hot-update task directly inside the active workbench directory.')
    task = read_json(plain(directory / 'task.json'))
    require(task.get('schemaVersion') == 1 and task.get('taskId') == directory.name
            and task.get('mode') in ('acceptance', 'production'), 'The task marker is invalid.')
    for path in ('UnityProject', 'Release/Package', 'Proof/public-current.json', 'Proof/publication.json',
                 'Simulator/Store', 'Simulator/trusted.json'):
        plain(directory / path)
    return directory, task


def new_task(mode):
    active, _, _ = roots()
    directory = active / ('hotupdate-' + uuid4().hex)
    directory.mkdir()
    task = {'schemaVersion': 1, 'taskId': directory.name, 'mode': mode, 'createdAtUtc': timestamp()}
    write_json(directory / 'task.json', task)
    return dict(task, taskDirectory=str(directory))


def copy_file(source, target):
    source = plain(source)
    copy_verified(source, target, file_hash(source), source.stat().st_size)


def archive_resource_workflow(report_path, task_directory, archive_root):
    """Retain the inputs that subsequent Update and Reuse builds still open."""
    sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'ResourcePacking'))
    from resource_workflow import core_report, workflow

    report_path, archive_root = plain(report_path), plain(archive_root)
    _, retention, _ = roots()
    require(archive_root.is_relative_to(retention), 'Resource lineage must be retained outside disposable tasks.')
    report, manifest, descriptor = workflow(report_path)
    if not report_path.is_relative_to(task_directory):
        active, _, disposable = roots()
        lineage_paths = [report_path, plain(report['catalogPath']), plain(report['workflowPath']),
                         plain(descriptor['baselineResourceReport']),
                         *(plain(descriptor[k]['path']) for k in ('sourceSnapshot', 'layoutContract', 'contentState'))]
        require(not any(p.is_relative_to(active) or p.is_relative_to(disposable) for p in lineage_paths),
                'The previous resource report depends on temporary files. Retain it before completing this task.')
        return report_path

    if descriptor['mode'] == 'update':
        active, _, disposable = roots()
        baseline = plain(descriptor['baselineResourceReport'])
        require(not baseline.is_relative_to(active) and not baseline.is_relative_to(disposable),
                'Retain the original baseline before retiring this update task.')
        archive_resource_workflow(baseline, task_directory, archive_root)

    require(hex_id(report['resourceReleaseId']), 'The retained resource ID is invalid.')
    destination = inside(archive_root, report['resourceReleaseId'])
    saved_report = destination / 'resource-build-report.json'
    if destination.exists():
        existing, existing_manifest, existing_descriptor = workflow(saved_report)
        require(existing_manifest == manifest
                and existing['resourceManifestSha256'] == report['resourceManifestSha256']
                and existing_descriptor['resourceFingerprint'] == descriptor['resourceFingerprint']
                and existing_descriptor['contentState']['sha256'] == descriptor['contentState']['sha256'],
                'The retained resource version already exists with different contents.')
        archive_resource_workflow(saved_report, task_directory, archive_root)
        return saved_report

    temporary = destination.with_name('.pending-' + uuid4().hex)
    temporary.mkdir(parents=True)
    source_payload = plain(report['catalogPath']).parent
    payload_name = Path('Payload')
    for name in ('catalog_0.1.json', 'catalog_0.1.hash', 'resource-manifest.json',
                 *(item['relativePath'] for item in manifest['bundles'])):
        copy_file(inside(source_payload, name), inside(temporary / payload_name, name))

    old_snapshot = descriptor['sourceSnapshot']
    old_layout = descriptor['layoutContract']
    for old, relative in ((old_snapshot, 'source-inputs.json'), (old_layout, 'layout-contract.json')):
        copy_verified(plain(old['path']), temporary / relative, old['sha256'], Path(old['path']).stat().st_size)
        old['path'] = str(destination / relative)
    report['catalogPath'] = str(destination / payload_name / 'catalog_0.1.json')
    report['resourceManifestPath'] = str(destination / payload_name / 'resource-manifest.json')
    report['layoutContractPath'] = old_layout['path']
    report['sourceSnapshotPath'] = old_snapshot['path']
    if 'outputDirectory' in report:
        report['outputDirectory'] = str(destination)
    if descriptor['mode'] == 'baseline':
        old_state = descriptor['contentState']
        filename = 'original-addressables-content-state.bin'
        copy_verified(plain(old_state['path']), temporary / filename, old_state['sha256'], Path(old_state['path']).stat().st_size)
        old_state['path'] = str(destination / filename)
        descriptor['baselineResourceReport'] = str(saved_report)
    if 'contentStatePath' in report:
        report['contentStatePath'] = descriptor['contentState']['path']
    if 'baselineResourceReport' in report:
        report['baselineResourceReport'] = descriptor['baselineResourceReport']
    report['workflowPath'] = str(destination / 'workflow.json')
    descriptor['resourceReportCoreSha256'] = digest(json_bytes(core_report(report)))
    write_json(temporary / 'workflow.json', descriptor)
    report['workflowSha256'] = file_hash(temporary / 'workflow.json')
    write_json(temporary / saved_report.name, report)
    os.rename(temporary, destination)
    workflow(saved_report)
    return saved_report


def complete_task(directory):
    directory, task = read_task(directory)
    _, retention, disposable = roots()
    # Enumerate with reparse checks before moving the tree into the manually clearable directory.
    tree_files(directory)
    receipt_path = inside(directory, 'Proof/publication.json')
    receipt = read_json(receipt_path)
    require(receipt.get('taskId') == task['taskId'] and receipt.get('mode') == task['mode']
            and receipt.get('status') in ('published', 'already-current') and receipt.get('publicPointerVerified') is True,
            'A matching published and verified receipt is required. Staged or failed work stays active.')
    pointer = inside(directory, 'Proof/public-current.json')
    require(file_hash(pointer) == receipt.get('publicPointerSha256'), 'The downloaded pointer differs from the receipt.')
    manifest_path = inside(directory, 'Release/Package/package.json')
    manifest = read_json(manifest_path)
    require(manifest.get('releaseId') == receipt.get('releaseId')
            and manifest.get('files', {}).get('current.json', {}).get('sha256') == file_hash(pointer),
            'The publication does not match the task package.')

    retained = plain(retention / ('本地验收' if task['mode'] == 'acceptance' else '资源发布') / directory.name)
    moved = plain(disposable / directory.name)
    require(not moved.exists(), 'A retired task with this ID already exists.')
    summary = dict(receipt, retainedAtUtc=timestamp(), safeToClear=str(moved))
    if task['mode'] == 'production':
        build_summary = read_json(inside(directory, 'Release/release-summary.json'))
        require(build_summary.get('releaseId') == receipt['releaseId'], 'The native build summary belongs to a different release.')
        baseline = archive_resource_workflow(build_summary['resourceReport'], directory, retention / '资源基线')
        summary['retainedResourceReport'] = str(baseline)
    if retained.exists():
        previous = read_json(plain(retained / '完成记录.json'))
        require(all(previous.get(k) == summary.get(k) for k in
                    ('taskId', 'mode', 'releaseId', 'publicPointerSha256', 'retainedResourceReport')),
                'A different completion record already exists.')
        require(file_hash(plain(retained / pointer.name)) == file_hash(pointer)
                and file_hash(plain(retained / manifest_path.name)) == file_hash(manifest_path),
                'Existing retained files differ from the task evidence.')
    else:
        retained.parent.mkdir(parents=True, exist_ok=True)
        temporary = retained.with_name('.pending-' + uuid4().hex)
        temporary.mkdir()
        copy_file(pointer, temporary / pointer.name)
        copy_file(manifest_path, temporary / manifest_path.name)
        write_json(temporary / '完成记录.json', summary)
        os.rename(temporary, retained)
    os.rename(directory, moved)
    return {'status': 'retired', 'taskId': task['taskId'], 'retainedDirectory': str(retained), 'safeToClear': str(moved)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('command', choices=('new', 'check', 'complete'))
    parser.add_argument('--task', type=Path)
    parser.add_argument('--mode', choices=('production', 'acceptance'), default='production')
    args = parser.parse_args()
    if args.command == 'new':
        result = new_task(args.mode)
    else:
        require(args.task, 'Supply the active task directory.')
        if args.command == 'complete':
            result = complete_task(args.task)
        else:
            directory, task = read_task(args.task)
            result = dict(task, taskDirectory=str(directory))
    print(json.dumps(result, ensure_ascii=False))


if __name__ == '__main__':
    main()
