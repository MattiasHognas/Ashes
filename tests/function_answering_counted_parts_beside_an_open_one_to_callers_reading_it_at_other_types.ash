// expect: s1s1-b,s1 s1s1-b,s1s1s1-s1s1-s1s1 s1-b,s1s1,ls1-s1 s1s1s1-b,s1rs1s1-s1 10000
type Rec =
    | name: Str
    | jobs: List(Str)

type Held(a) =
    | texts: List(Str)
    | open: Maybe(a)

let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive make (n: Int) =
    if n <= 0
    then []
    else str(n) :: make(n - 1)

let join ts = Ashes.Text.join(",")(ts)

let ofClosure f =
    match f with
        | Some(g) -> g(Unit)
        | None -> "-"

let ofText f =
    match f with
        | Some(s) -> s + ""
        | None -> "-"

let ofList f =
    match f with
        | Some(xs) -> join(xs)
        | None -> "-"

let ofRec f =
    match f with
        | Some(r) -> r.name + join(r.jobs)
        | None -> "-"

let recursive pairsRead n =
    if n <= 0
    then []
    else
        (let ts = make(n)
        in (None, "b" :: ts)) :: pairsRead(n - 1)

let recursive pairsCalled n =
    if n <= 0
    then []
    else
        (let ts = make(n)
        in (None, "b" :: ts)) :: pairsCalled(n - 1)

let recursive failsAsText n =
    if n <= 0
    then []
    else
        Error(str(n)) :: failsAsText(n - 1)

let recursive failsAsList n =
    if n <= 0
    then []
    else
        Error(str(n)) :: failsAsList(n - 1)

let recursive failsAsRec n =
    if n <= 0
    then []
    else
        Error(str(n)) :: failsAsRec(n - 1)

let recordAsText n = Held(texts = make(n), open = None)

let recordAsList n = Held(texts = make(n), open = None)

let recordAsRec n = Held(texts = make(n), open = None)

let through n = (str(n), recordAsText(n), failsAsText(n))

let recursive read show xs acc =
    match xs with
        | [] -> acc
        | (f, ts) :: rest -> read(show)(rest)(acc + show(f) + join(ts))

let recursive said show xs acc =
    match xs with
        | [] -> acc
        | Ok(v) :: rest -> said(show)(rest)(acc + show(v))
        | Error(e) :: rest -> said(show)(rest)(acc + e)

let held show h = show(h.open) + join(h.texts)

let all show t =
    match t with
        | (s, h, fs) ->
            s + held(show)(h) + said(given (v) -> show(None) + v)(fs)("")

let closures n =
    read(ofClosure)((Some(given (u: Unit) -> str(n)), [str(n)]) :: pairsCalled(n))("")

let texts n =
    read(ofText)((n
    |> str
    |> Some, [str(n)]) :: pairsRead(n))("") + said(given (s) -> s + "")(Ok(str(n)) :: failsAsText(n))("") + held(ofText)(recordAsText(n)) + all(ofText)(through(n))

let lists n =
    read(ofList)((Some([str(n)]), []) :: pairsRead(n))("") + said(join)(Ok([str(n), "l"]) :: failsAsList(n))("") + held(ofList)(recordAsList(n))

let records n =
    read(ofRec)((Some(Rec(name = str(n), jobs = [str(n)])), [str(n)]) :: pairsRead(n))("") + said(given (r) -> r.name + join(r.jobs))(Ok(Rec(name = "r", jobs = [str(n)])) :: failsAsRec(n))("") + held(ofRec)(recordAsRec(n))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else rounds(i - 1)(acc + Ashes.Text.length(closures(i % 4) + texts(i % 4) + lists(i % 4) + records(i % 4)))

Ashes.IO.print(closures(1) + " " + texts(1) + " " + lists(1) + " " + records(1) + " " + Ashes.Text.fromInt(rounds(100)(0)))
