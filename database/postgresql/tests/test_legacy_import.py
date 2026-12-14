"""Check release imports preserve legacy data and explicitly backfill FR7 fields."""
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('legacy_import', Path(__file__).parents[1] / 'generate_legacy_import.py')
legacy = importlib.util.module_from_spec(spec)
spec.loader.exec_module(legacy)


class LegacyImportTests(unittest.TestCase):
    def test_fr7_defaults_do_not_mutate_source_or_overwrite_explicit_values(self):
        source = {'blockage_check_interval_minutes': 30}
        actual = legacy.legacy_row('warehouse', source)
        self.assertEqual(source, {'blockage_check_interval_minutes': 30})
        self.assertEqual(actual['blockage_check_interval_minutes'], 30)
        self.assertEqual(actual['order_blockage_threshold_minutes'], 15)

    def test_status_clock_backfill_matches_original_creation_time(self):
        for table in ('order', 'shipment', 'transfer'):
            with self.subTest(table=table):
                row = legacy.legacy_row(table, {'created_at': '2020-01-02T03:04:05Z'})
                self.assertEqual(row['status_changed_at'], row['created_at'])
                row['status_changed_at'] = '2021-02-03T04:05:06Z'
                self.assertEqual(legacy.legacy_row(table, row)['status_changed_at'], row['status_changed_at'])

    def test_does_not_invent_missing_legacy_fields(self):
        self.assertNotIn('created_at', legacy.legacy_row('warehouse', {}))
        self.assertNotIn('status_changed_at', legacy.legacy_row('order', {}))
        with self.assertRaises(ValueError):
            legacy.legacy_row('warehouse', [])

    def test_full_release_import_matches_all_source_counts_and_fr7_backfill(self):
        with tempfile.TemporaryDirectory() as output:
            with patch.object(legacy, 'OUTPUT', Path(output)):
                legacy.main()
            manifest = json.loads((Path(output) / 'legacy-import-manifest.json').read_text())
            sql = (Path(output) / 'import-legacy-json.sql').read_text()
            self.assertEqual(len(manifest['sources']), 15)
            for table, entity in legacy.ENTITIES:
                original = json.loads((legacy.ROOT / 'data' / (table + '.json')).read_text())
                self.assertEqual(manifest['sources'][table]['records'], len(original))
                if table not in {'warehouse', 'order', 'shipment', 'transfer'}:
                    continue
                header = next(line for line in sql.splitlines() if line.startswith(f'COPY public."{table}" '))
                columns = [name for name, _ in legacy.entity_columns(entity)]
                values = sql.split(header + '\n', 1)[1].splitlines()[0].split('\t')
                if table == 'warehouse':
                    for column in columns:
                        if 'blockage' in column:
                            self.assertEqual(values[columns.index(column)], '15')
                else:
                    self.assertEqual(values[columns.index('status_changed_at')], values[columns.index('created_at')])
            self.assertTrue(sql.rstrip().endswith('ORDER BY table_name;'))


if __name__ == '__main__':
    unittest.main()
