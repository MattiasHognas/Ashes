// expect: made|wrote|wrote|wrote|wrote|read:first ä|read:漢字 text|read:bytes|line:one 漢|line:two|chunk:one|exists:true|exists:false|names:data ä.txt,sub 漢,åäö.txt,漢字.txt,😀.bin|inner:深い ö.txt|executable|replaced|read:first ä|exists:false|seen:3000|removed|exists:false
import Ashes.IO
import Ashes.IO.Directory
import Ashes.IO.File
import Ashes.Text
import Ashes.Byte
let root = "names-outside-ascii ä漢😀"

let told label result =
    match result with
        | Error(message) -> "error " + label + ": " + message
        | Ok(_) -> label

let write path text =
    text
    |> Ashes.IO.File.writeText(root + path)
    |> told("wrote")

let read path =
    match Ashes.IO.File.readText(root + path) with
        | Error(message) -> "error read: " + message
        | Ok(text) -> "read:" + text

let there path =
    match Ashes.IO.File.exists(path) with
        | Error(message) -> "error exists: " + message
        | Ok(true) -> "exists:true"
        | Ok(false) -> "exists:false"

let listed label path =
    match Ashes.IO.Directory.entries(path) with
        | Error(message) -> "error entries: " + message
        | Ok(names) -> label + Ashes.Text.join(",")(names)

let lines path =
    match Ashes.IO.File.open(path) with
        | Error(message) -> "error open: " + message
        | Ok(opened) ->
            match Ashes.IO.File.readLine(opened) with
                | None -> "no line"
                | Some(first) ->
                    match Ashes.IO.File.readLine(opened) with
                        | None -> "one line"
                        | Some(second) -> "line:" + first + "|line:" + second

let chunk path =
    match Ashes.IO.File.open(path) with
        | Error(message) -> "error open: " + message
        | Ok(opened) ->
            match Ashes.IO.File.readChunk(opened)(3) with
                | Error(message) -> "error chunk: " + message
                | Ok(text) -> "chunk:" + text

// Each round converts the names again.
let recursive seen n total =
    if n == 0
    then "seen:" + Ashes.Text.fromInt(total)
    else
        match (Ashes.IO.File.exists(root + "/漢字.txt"), Ashes.IO.Directory.createAll(root + "/sub 漢")) with
            | (Ok(true), Ok(_)) -> seen(n - 1)(total + 1)
            | _ -> seen(n - 1)(total)

let steps _ =
    [root + "/sub 漢/深い ö.txt"
    |> Ashes.IO.Directory.createAll
    |> told("made"), write("/åäö.txt")("first ä"), write("/漢字.txt")("漢字 text"), write("/data ä.txt")("one 漢\ntwo\n"), "bytes"
    |> Ashes.Byte.fromText
    |> Ashes.IO.File.writeBytes(root + "/😀.bin")
    |> told("wrote"), read("/åäö.txt"), read("/漢字.txt"), read("/😀.bin"), lines(root + "/data ä.txt"), chunk(root + "/data ä.txt"), there(root + "/漢字.txt"), there(root + "/漢.txt"), listed("names:")(root), listed("inner:")(root + "/sub 漢"), root + "/😀.bin"
    |> Ashes.IO.File.makeExecutable
    |> told("executable"), root + "/漢字.txt"
    |> Ashes.IO.File.replace(root + "/åäö.txt")
    |> told("replaced"), read("/漢字.txt"), there(root + "/åäö.txt"), seen(3000)(0), root
    |> Ashes.IO.Directory.removeTree
    |> told("removed"), there(root)]

match Ashes.IO.Directory.removeTree(root) with
    | Error(message) -> Ashes.IO.print(message)
    | Ok(_) ->
        Unit
        |> steps
        |> Ashes.Text.join("|")
        |> Ashes.IO.print
