"""Compare package payloads after NuGet.org adds its repository signature."""
import sys
from zipfile import ZipFile


def payload(path):
    with ZipFile(path) as archive:
        return {name: archive.read(name) for name in archive.namelist()
                if name != ".signature.p7s"}


if payload(sys.argv[1]) != payload(sys.argv[2]):
    sys.exit("Published NuGet package differs from the staged release")
