from dataclasses import dataclass

ERROR = "erro"
WARNING = "aviso"
HINT = "dica"

_ORDER = {ERROR: 0, WARNING: 1, HINT: 2}


@dataclass
class Issue:
    level: str
    file: str
    message: str
    suggestion: str = ""

    def text(self):
        where = f"{self.file}: " if self.file else ""
        return f"{where}{self.message}" + (f" {self.suggestion}" if self.suggestion else "")


class IssueList(list):
    def error(self, file, message, suggestion=""):
        self.append(Issue(ERROR, file, message, suggestion))

    def warning(self, file, message, suggestion=""):
        self.append(Issue(WARNING, file, message, suggestion))

    def hint(self, file, message, suggestion=""):
        self.append(Issue(HINT, file, message, suggestion))

    @property
    def has_errors(self):
        return any(i.level == ERROR for i in self)

    def sorted(self):
        return sorted(self, key=lambda i: _ORDER[i.level])

    def count(self, level):
        return sum(1 for i in self if i.level == level)

    def summary(self):
        return f"{self.count(ERROR)} erro(s), {self.count(WARNING)} aviso(s), {self.count(HINT)} dica(s)."


def parse_cli_line(line):
    for level in (ERROR, WARNING, HINT):
        prefix = level + ": "
        if line.startswith(prefix):
            return Issue(level, "", line[len(prefix):])
    return None
