// expect: z2?,z1?,z2s,z1s,bz2!z2!bz2!,bz1!z1!bz1!,bz2!z2!,bz1!z1!,z2,z1, r11,-,y3y3,r44,-,y6y6,r77,-,y9y9,-,-,y12y12,r11,-,y3,r44,-,y6,r77,-,y9,r1010,-,y12, 20000 10168used!
// A list whose elements are written in the cell: a closure over the counter, a map wrapping each
// closure (named first or in place), a record holding one, and a type of several constructors whose
// arms change the constructor, keep the element or answer the empty one. Lists of 5000 elements are
// built and mapped on an ordinary stack; short fresh ones a hundred times, the source read again
// beside its mapped copy.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Box =
    | name: Str
    | go: Unit -> Str

type Act =
    | Say(Str)
    | Run(Str, Unit -> Str)
    | Stop

let mk (t: Str) =
    given (u: Unit) -> t

let recursive closures (s: Str) (n: Int) =
    if n <= 0
    then []
    else
        (given (u: Unit) -> s + Ashes.Text.fromInt(n)) :: closures(s)(n - 1)

let recursive wrapped (fs: List(Unit -> Str)) =
    match fs with
        | [] -> []
        | f :: rest ->
            (given (u: Unit) -> f(u) + "!") :: wrapped(rest)

let recursive named (fs: List(Unit -> Str)) =
    match fs with
        | [] -> []
        | f :: rest ->
            let g =
                given (u: Unit) -> f(u) + "?"
            in g :: named(rest)

let recursive some (fs: List(Unit -> Str)) =
    match fs with
        | [] -> []
        | f :: rest ->
            Some(given (u: Unit) -> f(u) + "s") :: some(rest)

let recursive boxes (fs: List(Unit -> Str)) =
    match fs with
        | [] -> []
        | f :: rest -> Box(name = "b" + f(Unit), go = f) :: boxes(rest)

let recursive rebox (bs: List(Box)) =
    match bs with
        | [] -> []
        | Box { name = m, go = f } :: rest ->
            Box(name = m, go = given (u: Unit) -> f(u) + m) :: rebox(rest)

let act (n: Int) =
    if n % 3 == 0
    then Say("y" + Ashes.Text.fromInt(n))
    else
        if n % 3 == 1
        then
            n
            |> Ashes.Text.fromInt
            |> mk
            |> Run("r" + Ashes.Text.fromInt(n))
        else Stop

let recursive acts (n: Int) (acc: List(Act)) =
    if n <= 0
    then acc
    else acts(n - 1)(act(n) :: acc)

let recursive change (xs: List(Act)) =
    match xs with
        | [] -> []
        | e :: rest ->
            (match e with
                | Say(s) ->
                    s
                    |> mk
                    |> Run(s)
                | Run(s, f) ->
                    if Ashes.Text.length(s) == 2
                    then e
                    else
                        if Ashes.Text.length(s) == 3
                        then Stop
                        else Say(s)
                | Stop -> e) :: change(rest)

let recursive show (fs: List(Unit -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> show(rest)(acc + f(Unit) + ",")

let recursive showSome (fs: List(Maybe(Unit -> Str))) (acc: Str) =
    match fs with
        | [] -> acc
        | Some(f) :: rest -> showSome(rest)(acc + f(Unit) + ",")
        | None :: rest -> showSome(rest)(acc + "-,")

let recursive showBox (bs: List(Box)) (acc: Str) =
    match bs with
        | [] -> acc
        | Box { name = m, go = f } :: rest -> showBox(rest)(acc + m + f(Unit) + ",")

let recursive showAct (xs: List(Act)) (acc: Str) =
    match xs with
        | [] -> acc
        | Say(s) :: rest -> showAct(rest)(acc + s + ",")
        | Run(s, f) :: rest -> showAct(rest)(acc + s + f(Unit) + ",")
        | Stop :: rest -> showAct(rest)(acc + "-,")

let recursive count (xs: List(a)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let once (s: Str) (n: Int) =
    (let fs = closures(s)(n)
    in
        let bs =
            fs
            |> wrapped
            |> boxes
        in
            show(named(fs))("") + showSome(some(fs))("") + showBox(rebox(bs))("") + showBox(bs)("") + show(fs)(""))

let choose (n: Int) =
    (let xs = acts(n)([])
    in
        showAct(change(xs))("") + showAct(xs)(""))

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.length(once("k" + Ashes.Text.fromInt(i % 7))(i % 4)) + Ashes.Text.length(choose(i % 14)))

let long (n: Int) =
    (let fs = closures("a" + Ashes.Text.fromInt(n))(n)
    in
        count(fs
        |> wrapped
        |> boxes
        |> rebox)(0) + count(named(fs))(0) + count(some(fs))(0) + count([]
        |> acts(n)
        |> change)(0))

Ashes.IO.print(once("z")(2) + " " + choose(12) + " " + Ashes.Text.fromInt(long(5000)) + " " + Ashes.Text.fromInt(loop(100)(0)) + usedThunk(0))
