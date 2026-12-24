// expect: word22word26.word21word22word26.word22word26.word22word26.word22word3word26.word23word24word11word13.word15word88word104.word11word13.;word33word39.word31word33word39.word3.word33word39.word32word4word39.word33word34word11word13.word15word88word104.word11word13.;word44word52.word41word44word52.word4.word44word52.word42word5word52.word43word44word11word13.word15word88word104.word11word13.
// A match binds the whole record a call made, a closure among its fields, and an arm answers one of its
// fields, hands it to the next round of a loop or updates the record: the record goes with the arm.
type Rec =
    | go: Int -> Str
    | tags: List(Str)
    | name: Str

type Outer =
    | first: Int -> Str
    | inner: Rec

let tx (i: Int) = "word" + Ashes.Text.fromInt(i)

let mk (i: Int) =
    (let t = tx(i)
    in
        given (x: Int) -> t + Ashes.Text.fromInt(x))

let recursive joined xs =
    match xs with
        | [] -> "."
        | x :: rest -> x + joined(rest)

let rec (i: Int) = Rec(go = mk(i), tags = [tx(i * 11), tx(i * 13)], name = tx(i + 7))

let outer (i: Int) = Outer(first = mk(i + 5), inner = rec(i))

let tags (i: Int) =
    match rec(i) with
        | r -> r.tags

let go (i: Int) =
    match rec(i) with
        | r -> r.go

let beside (i: Int) =
    match (rec(i), i) with
        | (r, _) -> r.tags

let chosen (i: Int) =
    match rec(i) with
        | r ->
            if i == 2
            then r.tags
            else [tx(i)]

let updated (i: Int) =
    match rec(i) with
        | r -> r with name = tx(i + 1)

let tail (i: Int) =
    match rec(i) with
        | r ->
            match r.tags with
                | _ :: t -> t
                | [] -> []

let wrapped (i: Int) =
    (let held =
        i
        |> rec
        |> Some
    in
        match held with
            | Some(r) -> r.go
            | None -> mk(1))

let within (i: Int) =
    (let held =
        i
        |> outer
        |> Some
    in
        match held with
            | Some(r) ->
                let q = r.inner
                in q.go
            | None -> mk(1))

let recursive lists (n: Int) (st: List(Str)) =
    if n == 0
    then st
    else
        match rec(n) with
            | r -> lists(n - 1)(r.tags)

let recursive closures (n: Int) (st: Int -> Str) =
    if n == 0
    then st
    else
        match (rec(n), n) with
            | (r, _) -> closures(n - 1)(r.go)

let recursive ending (n: Int) (st: List(Str)) =
    if n == 0
    then
        match rec(8) with
            | r -> r.tags
    else ending(n - 1)(tx(n) :: st)

let recursive given_on (n: Int) (st: List(Str)) =
    if n == 0
    then st
    else
        given_on(n - 1)(match rec(n) with
            | r -> r.tags)

let row (i: Int) =
    (let u = updated(i)
    in
        joined(tags(i)) + go(i)(1) + joined(beside(i)) + joined(chosen(i)) + joined(u.tags) + u.go(2) + u.name + joined(tail(i)) + wrapped(i)(3) + within(i)(4) + joined(lists(i)([])) + closures(i)(mk(9))(5) + joined(ending(i)([])) + joined(given_on(i)([])))

Ashes.IO.print(row(2) + ";" + row(3) + ";" + row(4))
