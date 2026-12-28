// expect: s2s1-s2s1=s2s1+|s2s2s1~s2s2s1-|ts2s1s2s1 33000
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

let recursive names (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> names(rest)(acc + x)

let ofText f =
    match f with
        | Some(s) -> s + ""
        | None -> "-"

let ofList f =
    match f with
        | Some(xs) -> names(xs)("")
        | None -> "="

let ofRec f =
    match f with
        | Some(r) -> r.name
        | None -> "~"

let ofClosure f =
    match f with
        | Some(g) -> g(Unit)
        | None -> "+"

let record n = Held(texts = make(n), open = None)

let pair n = (str(n), record(n))

let recursive fails (n: Int) =
    if n <= 0
    then []
    else
        Error(str(n)) :: fails(n - 1)

let held show h = names(h.texts)("") + show(h.open)

let paired show p =
    match p with
        | (s, h) -> s + held(show)(h)

let recursive said show xs acc =
    match xs with
        | [] -> acc
        | Ok(v) :: rest -> said(show)(rest)(acc + show(Some(v)))
        | Error(e) :: rest -> said(show)(rest)(acc + e)

let line (n: Int) =
    held(ofText)(record(n)) + held(ofList)(record(n)) + held(ofClosure)(record(n)) + "|" + paired(ofRec)(pair(n)) + paired(ofText)(pair(n)) + "|" + said(ofText)(Ok("t") :: fails(n))("") + said(ofRec)(fails(n))("")

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.length(line(i % 4)))

Ashes.IO.print(line(2) + " " + Ashes.Text.fromInt(rounds(1000)(0)))
