import json
import unittest

from jsonschema import ValidationError

from graphs.report_contract import contract_directory, parse_report_message


class ReportContractTests(unittest.TestCase):
    def test_shared_contract_fixtures(self) -> None:
        fixtures = json.loads((contract_directory() / "agent-report-v1.fixtures.json").read_text(encoding="utf-8"))
        for fixture in fixtures:
            with self.subTest(message=fixture["message_type"], valid=fixture["valid"]):
                payload = json.dumps(fixture["payload"], ensure_ascii=False)
                if fixture["valid"]:
                    parse_report_message(fixture["message_type"], payload)
                else:
                    with self.assertRaises(ValidationError):
                        parse_report_message(fixture["message_type"], payload)

    def test_duplicate_keys_and_nonfinite_numbers_rejected(self) -> None:
        for payload in ('{"schema_version":"1.0","schema_version":"1.0"}', '{"value":NaN}'):
            with self.assertRaises(ValueError):
                parse_report_message("AnalysisInput", payload)
