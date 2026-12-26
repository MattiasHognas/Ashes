// expect: used! |1l1;#2893#1l1;|1l1;2l2;e3;1l4;2l5;e6;1l7;#2893#1l1;2l2;e3;1l4;2l5;e6;1l7;|5560|1l2lew2le1l#2893#1l2lew2le1l|2l1;2l2;2l3;1l4;2l5;e6;2l7;#2893#2l1;2l2;2l3;1l4;2l5;e6;2l7;|s0;1l1;#2893#s0;1l1;|1l1;2l2;e3;1l4;2l5;s0;#2893#1l1;2l2;e3;1l4;2l5;s0;
// A loop stores the closure a call returns straight into a cell of its next round: a record's field
// or a variant's, consed onto its accumulator, chosen by an if, in a record that replaces the last
// one, and in one handed on beside it. Each is called twice after the loop, with 1,000 allocations
// between. Run 0, 1, 5, 7 and 1,000 rounds.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let hold (xs: List(Str)) = xs

let first f =
    Unit
    |> f
    |> Ashes.Text.length

let headOr (x: Str) (rest: List(Str)) =
    match rest with
        | [] -> x
        | y :: _ -> y

let over (g: Str -> Str) (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            given (u: Unit) ->
                rest
                |> headOr(x)
                |> g
        | [] ->
            given (u: Unit) -> "e"

type Holder =
    | run: Unit -> Str
    | tag: Int

let recursive holders (i: Int) (g: Str -> Str) fs =
    if i == 0
    then fs
    else
        holders(i - 1)(g)(Holder(run = []
        |> build(i % 3)
        |> over(g), tag = i) :: fs)

let recursive callHolders fs (acc: Str) =
    match fs with
        | [] -> acc
        | Holder { run = f, tag = n } :: rest -> callHolders(rest)(acc + f(Unit) + Ashes.Text.fromInt(n) + ";")

let gl =
    given (s: Str) -> s + "l"

type Act =
    | Run(Unit -> Str)
    | Wait(Str)

let recursive acts (i: Int) (g: Str -> Str) fs =
    if i == 0
    then fs
    else
        acts(i - 1)(g)((if i % 4 == 0
        then Wait("w")
        else
            []
            |> build(i % 3)
            |> over(g)
            |> Run) :: fs)

let recursive callActs fs s =
    match fs with
        | [] -> s
        | Run(f) :: rest -> callActs(rest)(s + f(Unit))
        | Wait(w) :: rest -> callActs(rest)(s + w)

let recursive chosen (i: Int) (g: Str -> Str) fs =
    if i == 0
    then fs
    else
        chosen(i - 1)(g)(Holder(run = if i % 2 == 0
        then
            []
            |> build(i % 3)
            |> over(g)
        else
            []
            |> build(2)
            |> over(g), tag = i) :: fs)

let recursive newest (i: Int) (g: Str -> Str) (h: Holder) =
    if i == 0
    then h
    else
        newest(i - 1)(g)(Holder(run = []
        |> build(i % 3)
        |> over(g), tag = i))

let recursive beside (i: Int) (g: Str -> Str) (h: Holder) fs =
    if i == 0
    then h :: fs
    else
        beside(i - 1)(g)(Holder(run = []
        |> build(i % 3)
        |> over(g), tag = i))(h :: fs)

let start =
    Holder(run = given (_u) -> "s", tag = 0)

let twice show v =
    (let one = show(v)
    in
        one + "#" + Ashes.Text.fromInt(noise(1000)) + "#" + show(v))

let hs v = callHolders(v)("")

let len (n: Int) =
    []
    |> holders(n)(gl)
    |> hs
    |> Ashes.Text.length
    |> Ashes.Text.fromInt

Ashes.IO.print(usedThunk(0) + " " + hs(holders(0)(gl)([])) + "|" + twice(hs)(holders(1)(gl)([])) + "|" + twice(hs)(holders(7)(gl)([])) + "|" + len(1000) + "|" + twice(given (v: List(Act)) -> callActs(v)(""))(acts(7)(gl)([])) + "|" + twice(hs)(chosen(7)(gl)([])) + "|" + twice(hs)([newest(0)(gl)(start), newest(1000)(gl)(start)]) + "|" + twice(hs)(beside(5)(gl)(start)([])))
