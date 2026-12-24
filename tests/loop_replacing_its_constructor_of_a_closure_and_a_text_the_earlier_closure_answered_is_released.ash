// expect: 11!2 | 33!|t3,44!k | 11!22!,t1- | 0 x
// A loop hands on a constructor of a closure beside a list literal holding the text the closure of
// the round before it answered. The closure is made by a local function and has no copy, so the
// loop keeps it beside its state. The loop returns the state as it is, and the function that asked
// for it releases every text and closure behind it.
let wrapOf (n: Int) =
    (let pad = Ashes.Text.fromInt(n)
    in
        let recursive rep acc k =
            if k <= Ashes.Text.byteLength(pad)
            then acc
            else rep(acc + acc)(k - 1)
        in
            let mk (n: Int) =
                let xs = Ashes.Text.fromInt(n)
                in
                    given (u: Unit) -> rep(xs)(2)
            in
                let wrap (n: Int) =
                    let f = mk(n)
                    in
                        given (u: Unit) -> f(u) + "!"
                in wrap(n))

type Held =
    | Held(Unit -> Str, List(Str))

type Kept =
    | Kept(Unit -> Str, List(Str), Str)

type Nested =
    | Nested(Unit -> Str, List(List(Str)))

let recursive replaced (i: Int) (b: Held) =
    if i == 0
    then b
    else
        match b with
            | Held(f, _) ->
                [f(Unit)]
                |> Held(wrapOf(i))
                |> replaced(i - 1)

let recursive chosen (i: Int) (b: Kept) =
    if i <= 2
    then b
    else
        match b with
            | Kept(f, _, s) ->
                if i % 3 == 0
                then
                    "|"
                    |> Kept(wrapOf(i))([s, f(Unit) + "k"])
                    |> chosen(i - 1)
                else
                    "t" + Ashes.Text.fromInt(i - 1)
                    |> Kept(f)([f(Unit)])
                    |> chosen(i - 1)

let recursive nested (i: Int) (b: Nested) =
    if i == 0
    then b
    else
        match b with
            | Nested(f, _) ->
                [[f(Unit)], ["t" + Ashes.Text.fromInt(i), ""]]
                |> Nested(wrapOf(i))
                |> nested(i - 1)

let shownReplaced (n: Int) =
    match []
    |> Held(given (u) -> "x")
    |> replaced(n) with
        | Held(f, xs) ->
            f(Unit) + Ashes.Text.fromInt(Ashes.Text.byteLength(Ashes.Text.join("")(xs)) - 1)

let shownChosen (n: Int) =
    match ""
    |> Kept(wrapOf(4))([])
    |> chosen(n) with
        | Kept(f, xs, s) -> f(Unit) + s + Ashes.Text.join(",")(xs)

let shownNested (n: Int) =
    (let last =
        []
        |> Nested(given (u) -> "1!")
        |> nested(n)
    in
        match last with
            | Nested(f, xss) ->
                f(Unit) + Ashes.Text.join(",")(Ashes.Collection.List.map(Ashes.Text.join("-"))(xss)))

let recursive again (k: Int) (size: Int) =
    if k == 0
    then size
    else
        again(k - 1)(size + Ashes.Text.byteLength(shownReplaced(k)) - 4)

Ashes.IO.print(shownReplaced(3) + " | " + shownChosen(4) + " | " + shownNested(2) + " | " + Ashes.Text.fromInt(again(3)(0)) + " x")
