import json
from decimal import Decimal
from functools import lru_cache
from pathlib import Path
from typing import Any

from jsonschema import Draft202012Validator

MESSAGE_TYPES = frozenset({
    "AnalysisInput", "AnalysisOutput", "WriterInput", "WriterOutput",
    "SemanticReviewInput", "SemanticReviewOutput",
    "SupplementaryEvidenceRequest", "SupplementaryEvidenceResult", "AnalyzerModelInput",
})


def contract_directory() -> Path:
    packaged = Path(__file__).resolve().parents[1] / "contracts"
    return packaged if packaged.is_dir() else Path(__file__).resolve().parents[2] / "contracts"


def _unique_pairs(pairs: list[tuple[str, Any]]) -> dict[str, Any]:
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("Duplicate JSON member")
        result[key] = value
    return result


def _invalid_constant(_: str) -> None:
    raise ValueError("Non-finite JSON number")


@lru_cache(maxsize=len(MESSAGE_TYPES))
def schema_validator(message_type: str) -> Draft202012Validator:
    if message_type not in MESSAGE_TYPES:
        raise ValueError("Unsupported report message type")
    schema = json.loads((contract_directory() / "agent-report-v1.schema.json").read_text(encoding="utf-8"))
    schema["$ref"] = "#/$defs/" + message_type
    Draft202012Validator.check_schema(schema)
    return Draft202012Validator(schema, format_checker=Draft202012Validator.FORMAT_CHECKER)


def parse_structured_candidate(payload: str) -> dict[str, Any]:
    value = json.loads(payload, parse_float=Decimal, parse_constant=_invalid_constant,
                       object_pairs_hook=_unique_pairs)
    if not isinstance(value, dict):
        raise ValueError("Candidate must be a JSON object")
    return value


def parse_report_message(message_type: str, payload: str) -> dict[str, Any]:
    # Preserve exact decimals and reject duplicate members and non-finite numbers.
    value = json.loads(payload, parse_float=Decimal, parse_constant=_invalid_constant,
                       object_pairs_hook=_unique_pairs)
    schema_validator(message_type).validate(value)
    return value
