"""The versioned project example is portable and all stored paths are absolute."""

import copy
import json
from pathlib import Path

import jsonschema
import pytest

CONTRACTS = Path(__file__).resolve().parents[2] / "contracts"


def test_project_schema_and_example():
    schema = json.loads((CONTRACTS / "project.schema.json").read_text())
    jsonschema.Draft202012Validator.check_schema(schema)
    project = json.loads((CONTRACTS / "examples/project_v1.json").read_text())
    validator = jsonschema.Draft202012Validator(schema)
    validator.validate(project)
    for path in ["D:/video.mp4", "D:" + chr(92) + "video.mp4",
                 chr(92) * 2 + "server" + chr(92) + "share" + chr(92) + "video.mp4",
                 "/home/video.mp4"]:
        validator.validate({**project, "source_path": path})
    for override in [{"schema_version": "project/2"}, {"source_path": "relative.mp4"},
                     {"max_people": 3}, {"clips": [{"name": "../clip", "start_s": 0, "end_s": 1}]}]:
        invalid = copy.deepcopy(project)
        invalid.update(override)
        with pytest.raises(jsonschema.ValidationError):
            validator.validate(invalid)
