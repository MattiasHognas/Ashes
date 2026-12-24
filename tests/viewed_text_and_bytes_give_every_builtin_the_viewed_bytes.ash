// expect: tree7tree7tree7|tree7tree7|tree7|differing: none
// expect-stderr: tree7tree7
// A text or Bytes value may be a view of another one's bytes. Each builtin is given such a view and an equal text made fresh, and the names of the builtins whose results differ are listed.
import Ashes.IO
import Ashes.IO.File
import Ashes.IO.Directory
import Ashes.IO.Environment
import Ashes.Text
import Ashes.Byte
import Ashes.Text.Regex
import Ashes.Task
import Ashes.Task.Parallel
let made (s: Str) (n: Int) = s + Ashes.Text.fromInt(n)

let recursive differing (checks: List((Str, Bool))) (acc: Str) =
    match checks with
        | [] -> acc
        | (_, true) :: rest -> differing(rest)(acc)
        | (name, false) :: rest -> differing(rest)(acc + name + ",")

let unitText r =
    match r with
        | Error(m) -> m
        | Ok(_) -> "ok"

let textFile (path: Str) (text: Str) =
    match Ashes.IO.File.writeText(path)(text) with
        | Error(m) -> "write " + m
        | Ok(_) ->
            match Ashes.IO.File.readText(path) with
                | Ok(t) -> t
                | Error(m) -> "read " + m

let bytesFile (path: Str) (b: Bytes) =
    match Ashes.IO.File.writeBytes(path)(b) with
        | Error(m) -> "write " + m
        | Ok(_) ->
            match Ashes.IO.File.readAllBytes(path) with
                | Ok(t) ->
                    t
                    |> Ashes.Byte.length
                    |> Ashes.Byte.subText(t)(0)
                | Error(m) -> "read " + m

let firstLine (path: Str) =
    match Ashes.IO.File.open(path) with
        | Error(m) -> m
        | Ok(file) ->
            match Ashes.IO.File.readLine(file) with
                | None -> "no line"
                | Some(line) -> line

let mapped (path: Str) =
    match Ashes.IO.File.mmap(path) with
        | Error(m) -> m
        | Ok(b) ->
            b
            |> Ashes.Byte.length
            |> Ashes.Byte.subText(b)(0)

let existing (path: Str) =
    match Ashes.IO.File.exists(path) with
        | Ok(true) -> "yes"
        | Ok(false) -> "no"
        | Error(m) -> m

let entriesOf (path: Str) =
    match Ashes.IO.Directory.entries(path) with
        | Ok(names) -> Ashes.Text.join(",")(names)
        | Error(m) -> m

let variable (name: Str) =
    match Ashes.IO.Environment.get(name) with
        | Ok(Some(v)) -> "set " + v
        | Ok(None) -> "unset"
        | Error(m) -> m

let intOf (t: Str) =
    match Ashes.Text.parseInt(t) with
        | Ok(n) -> Ashes.Text.fromInt(n)
        | Error(m) -> m

let floatOf (t: Str) =
    match Ashes.Text.parseFloat(t) with
        | Ok(f) -> Ashes.Text.fromFloat(f)
        | Error(m) -> m

let bigOf (t: Str) =
    match Ashes.Text.parseBigInt(t) with
        | Ok(b) -> Ashes.Text.fromBigInt(b)
        | Error(m) -> m

let regexOf (pattern: Str) (subject: Str) (replacement: Str) =
    match Ashes.Text.Regex.compile(pattern) with
        | Error(m) -> "compile " + m
        | Ok(re) ->
            let group =
                match Ashes.Text.Regex.captures(re)(subject) with
                    | Some(Some(g) :: _) -> g
                    | _ -> "none"
            in group + "|" + Ashes.Text.Regex.replace(re)(subject)(replacement)

let unconsed (t: Str) =
    match Ashes.Text.unconsText(t) with
        | None -> "empty"
        | Some((first, rest)) -> first + "." + rest

let viaTask (t: Str) =
    match t
    |> Ashes.Text.byteLength
    |> async
    |> Ashes.Task.run with
        | Ok(n) -> n
        | Error(_) -> -1

let viaParallel (t: Str) =
    match Ashes.Task.Parallel.both(given (_u: Unit) -> t + "!")(given (_u: Unit) -> Ashes.Text.byteLength(t)) with
        | (a, b) -> a + Ashes.Text.fromInt(b)

let allText (b: Bytes) =
    b
    |> Ashes.Byte.length
    |> Ashes.Byte.subText(b)(0)

let textChecks (v: Str) (f: Str) =
    [("eq", v == f), ("concat", v + "." + v == f + "." + f), ("byteLength", Ashes.Text.byteLength(v) == Ashes.Text.byteLength(f)), ("length", Ashes.Text.length(v) == Ashes.Text.length(f)), ("uncons", unconsed(v) == unconsed(f)), ("asciiUpper", Ashes.Text.asciiUpper(v) == Ashes.Text.asciiUpper(f)), ("asciiLower", Ashes.Text.asciiLower(v) == Ashes.Text.asciiLower(f)), ("compare", Ashes.Text.compare(v)(f) == 0), ("contains", Ashes.Text.contains(v)("ee") == Ashes.Text.contains(f)("ee")), ("containsNeedle", Ashes.Text.contains("a tree7 b")(v) == Ashes.Text.contains("a tree7 b")(f)), ("indexOf", Ashes.Text.indexOf(v)("e") == Ashes.Text.indexOf(f)("e")), ("startsWith", Ashes.Text.startsWith(v)("tr") == Ashes.Text.startsWith(f)("tr")), ("substring", Ashes.Text.substring(v)(1)(3) == Ashes.Text.substring(f)(1)(3)), ("trim", Ashes.Text.trim(v) == Ashes.Text.trim(f)), ("split", Ashes.Text.join("/")(Ashes.Text.split(v)("e")) == Ashes.Text.join("/")(Ashes.Text.split(f)("e"))), ("join", Ashes.Text.join(v)(["a", "b"]) == Ashes.Text.join(f)(["a", "b"])), ("task", viaTask(v) == viaTask(f)), ("parallel", viaParallel(v) == viaParallel(f))]

let numberChecks (v: Str) (f: Str) = [("parseInt", intOf(v) == intOf(f)), ("parseFloat", floatOf(v) == floatOf(f)), ("parseBigInt", bigOf(v) == bigOf(f))]

let bytesChecks (v: Bytes) (f: Bytes) =
    [("Byte.length", Ashes.Byte.length(v) == Ashes.Byte.length(f)), ("Byte.get", Ashes.Byte.get(v)(2) == Ashes.Byte.get(f)(2)), ("Byte.getU32Le", Ashes.Byte.getU32Le(v)(1) == Ashes.Byte.getU32Le(f)(1)), ("Byte.indexOf", Ashes.Byte.indexOf(v)(101)(0) == Ashes.Byte.indexOf(f)(101)(0)), ("Byte.compare", Ashes.Byte.compare(v)(f) == 0), ("Byte.hash", Ashes.Byte.hash(v) == Ashes.Byte.hash(f)), ("Byte.scanHash", Ashes.Byte.scanHash(v)(55)(0) == Ashes.Byte.scanHash(f)(55)(0)), ("Byte.subText", Ashes.Byte.subText(v)(1)(3) == Ashes.Byte.subText(f)(1)(3)), ("Byte.subView", Ashes.Byte.subView(v)(1)(3) == Ashes.Byte.subView(f)(1)(3)), ("Byte.append", allText(Ashes.Byte.append(v)(v)) == allText(Ashes.Byte.append(f)(f))), ("Byte.appendByte", allText(0
    |> Ashes.Byte.get(f)
    |> Ashes.Byte.appendByte(v)) == allText(0
    |> Ashes.Byte.get(f)
    |> Ashes.Byte.appendByte(f))), ("Byte.set", allText(0
    |> Ashes.Byte.get(f)
    |> Ashes.Byte.set(v)(1)) == allText(0
    |> Ashes.Byte.get(f)
    |> Ashes.Byte.set(f)(1))), ("Byte.copyRange", allText(Ashes.Byte.copyRange(v)(1)(v)(0)(3)) == allText(Ashes.Byte.copyRange(f)(1)(f)(0)(3))), ("File.writeBytes", bytesFile("viewed_bytes.bin")(v) == bytesFile("fresh_bytes.bin")(f))]

let regexChecks (v: Str) (f: Str) = [("regexSubject", regexOf("([a-z]+)([0-9])")(v)("<$2>") == regexOf("([a-z]+)([0-9])")(f)("<$2>")), ("regexPattern", regexOf(v)("a tree7 b")("-") == regexOf(f)("a tree7 b")("-")), ("regexReplacement", regexOf("e+")("a tree7 b")(v) == regexOf("e+")("a tree7 b")(f))]

// The steps on one path follow each other, so each is a binding of its own.
let pathChecks (v: Str) (f: Str) (path: Str) (moved: Str) =
    (let texts = textFile("viewed_text.txt")(v) == textFile("fresh_text.txt")(f)
    in
        let stored = textFile(path)(f) == f
        in
            let found = existing(path) == "yes"
            in
                let opened = firstLine(path) == f
                in
                    let map = mapped(path) == f
                    in
                        let bytes =
                            bytesFile(path)(Ashes.Byte.fromText(f)) == f
                        in
                            let replaced =
                                unitText(Ashes.IO.File.replace(path)(moved)) + existing(path) + existing(moved)
                            in
                                let created =
                                    unitText(Ashes.IO.Directory.createAll(path)) + entriesOf(path)
                                in
                                    let removed =
                                        unitText(Ashes.IO.Directory.removeTree(path)) + existing(path)
                                    in [("File.writeText", texts), ("text path", stored), ("exists path", found), ("open path", opened), ("mmap path", map), ("bytes path", bytes), ("replace paths", replaced == "oknoyes"), ("createAll path", created == "ok"), ("removeTree path", removed == "okno")])

let variableChecks (v: Str) (f: Str) (name: Str) = [("Environment.get", variable(name) == variable("PATH")), ("Environment.get unset", variable(v) == variable(f))]

let written (v: Str) =
    (let _ = Ashes.IO.write(v)
    in
        let _ =
            v
            |> Ashes.Byte.fromText
            |> Ashes.IO.writeBytes
        in
            let _ = Ashes.IO.write(v + "|")
            in
                let _ = Ashes.IO.writeBuffered(v)
                in
                    let _ = Ashes.IO.writeBuffered(v)
                    in
                        let _ = Ashes.IO.writeBuffered("|" + v + "|")
                        in
                            let _ = Ashes.IO.flush(Unit)
                            in
                                let _ = Ashes.IO.writeError(v)
                                in Ashes.IO.writeErrorLine(v))

let tail (whole: Str) use =
    match Ashes.Text.unconsText(whole) with
        | None -> "empty"
        | Some((_, rest)) -> use(rest)

let run (n: Int) =
    (let fresh = made("tree")(n)
    in
        tail(made("xtree")(n))(given (v: Str) ->
            let _ = written(v)
            in
                let texts =
                    differing(textChecks(v)(fresh))("")
                in
                    let regexes =
                        differing(regexChecks(v)(fresh))("")
                    in
                        let bytes =
                            differing(fresh
                            |> Ashes.Byte.fromText
                            |> bytesChecks(Ashes.Byte.fromText(v)))("")
                        in
                            let numbers =
                                tail(made("x4")(n))(given (d: Str) ->
                                    differing(n
                                    |> made("4")
                                    |> numberChecks(d))(""))
                            in
                                let paths =
                                    tail(made("xviewed_path")(n))(given (path: Str) ->
                                        tail(made("xmoved_path")(n))(given (moved: Str) ->
                                            tail("xPATH")(given (name: Str) ->
                                                ""
                                                |> differing(pathChecks(v)(fresh)(path)(moved))
                                                |> differing(variableChecks(v)(fresh)(name)))))
                                in texts + regexes + bytes + numbers + paths))

let found = run(7)

Ashes.IO.print("differing: " + (if found == ""
then "none"
else found))
