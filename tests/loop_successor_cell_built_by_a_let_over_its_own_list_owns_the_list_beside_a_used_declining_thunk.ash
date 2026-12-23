// expect: used! 41 165 1 182 35 30 70 2000 / 41 165 1 182 35 30 70 2000
// A let inside a loop's successor builds a cell over the list it binds, written there or by a helper
// inlined into the loop: consed onto the accumulator, in a pair, in a record, nested, one list in
// two cells, and as the loop's next value itself. The cell owns the reference it took, so the list
// is neither released under it nor kept past it. The answers are read twice, with other work between.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Both(List(Str), List(Str))
    | In(R, List(Str))

type Rec =
    | label: Str
    | parts: List(Str)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let len xs = Ashes.Collection.List.length(xs)

let size xs =
    xs
    |> Ashes.Text.join("")
    |> Ashes.Text.byteLength

let recursive weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> size(js)
        | Two(s, js) -> Ashes.Text.byteLength(s) + size(js)
        | Both(xs, ys) -> size(xs) + size(ys)
        | In(r, js) -> weight(r) + size(js)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let recursive recTotal (xs: List(Rec)) acc =
    match xs with
        | [] -> acc
        | x :: rest -> recTotal(rest)(acc + size(x.parts) + Ashes.Text.byteLength(x.label))

let make k =
    (let names = churn(k)([])
    in
        if k > 3
        then Two("k")(names)
        else Jobs(names))

let twice k =
    (let names = churn(k)([])
    in Both(names)(names))

let nested k =
    (let names = churn(k)([])
    in
        In(Two("in")(names))("x" :: names))

let label k =
    (let text = Ashes.Text.fromInt(k) + "text"
    in Two(text)([text, "lit"]))

let deep k =
    (let names = churn(k)([])
    in
        let other = churn(2)([])
        in
            if k % 3 == 0
            then Both(names)(other)
            else
                match other with
                    | first :: rest ->
                        In(Two(first)(rest))(names)
                    | [] -> Name("none"))

let recursive gather i acc =
    if i == 0
    then acc
    else gather(i - 1)(make(i) :: acc)

let recursive several i acc =
    if i == 0
    then acc
    else several(i - 1)(twice(i) :: nested(i) :: label(i) :: deep(i) :: acc)

let recursive held i last =
    if i == 0
    then last
    else
        i
        |> make
        |> held(i - 1)

let recursive shifted i older last sum =
    if i == 0
    then sum + weight(older) + weight(last)
    else
        shifted(i - 1)(last)(nested(i % 4))(sum + weight(older))

let recursive inPairs i acc =
    if i == 0
    then acc
    else
        inPairs(i - 1)((i, let names = churn(i)([])
        in Two("p")(names)) :: acc)

let recursive pairTotal xs acc =
    match xs with
        | [] -> acc
        | (n, r) :: rest -> pairTotal(rest)(acc + n + weight(r))

let recursive records i acc =
    if i == 0
    then acc
    else
        records(i - 1)((let names = churn(i)([])
        in Rec(label = "rec", parts = names)) :: acc)

let recursive readOn i acc sum =
    if i == 0
    then sum + total(acc)(0)
    else
        let outer = churn(i)([])
        in
            readOn(i - 1)((let names = "a" :: outer
            in Two("r")(names)) :: Both(outer)(outer) :: acc)(sum + len(outer))

let a = gather(8)([])

let b = several(5)([])

let c = held(6)(Name("n"))

let e = inPairs(5)([])

let f = records(5)([])

let noise =
    []
    |> churn(2000)
    |> len

let show v = Ashes.Text.fromInt(v)

let line u =
    [total(a)(0), total(b)(0), weight(c), shifted(30)(Name("o"))(Name("l"))(0), pairTotal(e)(0), recTotal(f)(0), readOn(5)([])(0), noise]
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(" ")

Ashes.IO.print(usedThunk(Unit) + " " + line(0) + " / " + line(1))
