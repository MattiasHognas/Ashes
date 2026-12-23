// expect: 300 | 104 | 2753 | 592 | 200 100z 100 | 200 200 | 492 | 394 788 | 103 | 103 | 1100000 1000
// Curried recursive functions that read an owned string of their scope and pass a tuple, a record
// or a tree before their last argument. The value goes into the running stage's environment as it is
// and the frame that built it owns what it holds. Tuples of new strings, of strings a call made and
// of the parts of the tuple handed in, swapped; a list and a tuple inside one; a record rebuilt and one
// updated; a growing tree; an optional string; the value returned through every level, captured by the
// closure returned, and read after further allocations.
let make (n: Int) = Ashes.Text.fromInt(n) + "ab"

let base = make(7)

type Rec =
    | name: Str
    | count: Int

type Tree =
    | Leaf
    | Node(Tree, Str, Tree)

let recursive sizeOf (t: Tree) =
    match t with
        | Leaf -> 0
        | Node(l, s, r) -> sizeOf(l) + Ashes.Text.byteLength(s) + sizeOf(r)

let recursive bytes (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> bytes(rest)(acc + Ashes.Text.byteLength(x))

let recursive counted (p: (Str, Int)) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then
        match p with
            | (s, k) -> Ashes.Text.byteLength(s) + k
    else
        match p with
            | (s, k) -> counted((s + "z", k + 1))(n - 1) + 1

let recursive made (p: (Str, Int)) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then
        match p with
            | (s, k) -> Ashes.Text.byteLength(s) + k
    else made((make(n), n))(n - 1) + 1

let recursive swapped (p: (Str, Str)) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then
        match p with
            | (s, k) -> Ashes.Text.byteLength(s + k)
    else
        match p with
            | (s, k) -> swapped((k + "z", s))(n - 1) + Ashes.Text.byteLength(s)

let recursive nested (p: (List(Str), (Str, Int))) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then
        match p with
            | (xs, (s, k)) -> bytes(xs)(k + Ashes.Text.byteLength(s))
    else
        match p with
            | (xs, (s, k)) -> nested((make(n) :: xs, (s + "z", k)))(n - 1) + 1

let recursive rebuilt (p: Rec) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then p
    else
        match rebuilt(Rec(name = p.name + "z", count = p.count + 1))(n - 1) with
            | r -> r

let recursive handed (p: (Str, Int)) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then p
    else
        match p with
            | (s, k) ->
                match handed((s + "z", k + 1))(n - 1) with
                    | r -> r

let recursive grown (t: Tree) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then sizeOf(t)
    else
        grown(Node(t)(make(n))(Leaf))(n - 1) + 1

let recursive closing (p: (Str, Int)) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then
        match p with
            | (s, k) ->
                given (y: Int) -> y + k + Ashes.Text.byteLength(s)
    else
        let f = closing((make(n), n))(n - 1)
        in
            match p with
                | (s, k) ->
                    given (y: Int) -> f(y) + Ashes.Text.byteLength(s)

let recursive perhaps (p: Maybe(Str)) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then
        match p with
            | None -> 0
            | Some(s) -> Ashes.Text.byteLength(s)
    else
        perhaps(n
        |> make
        |> Some)(n - 1) + 1

let recursive updated (p: Rec) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then p.name
    else updated((p with count = p.count + 1))(n - 1) + "z"

let recursive churn (n: Int) (acc: List(Int)) =
    if n <= 0
    then acc
    else churn(n - 1)(n :: acc)

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        match handed((make(i % 5), 0))(2) with
            | (s, k) -> rounds(i - 1)(acc + Ashes.Text.byteLength(s) + k + counted(("", 1))(1))

let r = rebuilt(Rec(name = "", count = 0))(100)

let pair = handed(("", 0))(100)

let f = closing(("", 0))(100)

let first = f(1)

let later =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(counted(("", 0))(100)) + " | " + show(made(("", 0))(100)) + " | " + show(swapped(("", make(1)))(100)) + " | " + show(nested(([], ("", 0)))(100)) + " | " + show(Ashes.Text.byteLength(r.name) + r.count) + " " + show(r.count) + "z " + show(Ashes.Text.byteLength(r.name)) + " | " + show(match pair with
    | (s, k) -> Ashes.Text.byteLength(s) + k) + " " + show(match pair with
    | (s, k) -> k + Ashes.Text.byteLength(s)) + " | " + show(grown(Leaf)(100)) + " | " + show(first) + " " + show(first + f(1)) + " | " + show(perhaps(None)(100)) + " | " + show(100
|> updated(Rec(name = make(5), count = 0))
|> Ashes.Text.byteLength) + " | " + show(rounds(100000)(0)) + " " + show(later))
