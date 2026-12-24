// expect: 2222!,3333!.1 2222!-1,2222!-1 1111!
// A loop whose state holds a function keeps it in the arena. Each round builds a literal of the text
// that function answers, binds it (or what a call made of it) with a `let` and puts the name into the
// next state. The texts wait beside the loop until its state is given back: here the loop answers the
// state to a caller, which reads it after further allocations.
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
                    given (u: Unit) -> rep(xs)(3)
            in
                let wrap (n: Int) =
                    let f = mk(n)
                    in
                        given (u: Unit) -> f(u) + "!"
                in wrap(n))

type Rows =
    | Rows(Unit -> Str, List(List(Str)))

type Held =
    | Held(Unit -> Str, List(Str))

let recursive rows (i: Int) (b: Rows) =
    if i == 0
    then b
    else
        match b with
            | Rows(f, xs) ->
                let t = [f(Unit), Ashes.Text.fromInt(i)]
                in
                    [t]
                    |> Rows(wrapOf(i + 1))
                    |> rows(i - 1)

let recursive joined (i: Int) (b: Held) =
    if i == 0
    then b
    else
        match b with
            | Held(f, xs) ->
                let t = Ashes.Text.join("-")([f(Unit), Ashes.Text.fromInt(i)])
                in
                    [t, t]
                    |> Held(wrapOf(i))
                    |> joined(i - 1)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let showRows (n: Int) =
    match []
    |> Rows(given (u) -> "x")
    |> rows(n) with
        | Rows(f, first :: _) ->
            if churn(200)([]) == 200
            then f(Unit) + "," + Ashes.Text.join(".")(first)
            else ""
        | Rows(f, _) -> f(Unit)

let showJoined (n: Int) =
    match []
    |> Held(given (u) -> "x")
    |> joined(n) with
        | Held(f, xs) ->
            if churn(200)([]) == 200
            then Ashes.Text.join(",")(xs)
            else f(Unit)

let lastOf (n: Int) =
    match []
    |> Held(given (u) -> "x")
    |> joined(n) with
        | Held(f, xs) -> f(Unit)

Ashes.IO.print(showRows(150) + " " + showJoined(150) + " " + lastOf(20))
