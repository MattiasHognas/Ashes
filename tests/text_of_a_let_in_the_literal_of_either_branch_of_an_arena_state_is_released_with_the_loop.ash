// expect: 2222!,2222!,2222! 2222!,2222!,2222! 3333!,x
// A loop whose state holds a function keeps it in the arena. Each round names a text of a `let` in the
// list literal of the next state, of either branch, once or twice; the `let` gives its own reference
// back at the end of the round, and the literal's references are given back when the state is. The
// state goes to a caller that reads the literal after further allocations. The third loop leaves
// after a single round.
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

type Held =
    | Held(Unit -> Str, List(Str))

let recursive state (i: Int) (b: Held) =
    if i == 0
    then b
    else
        match b with
            | Held(f, xs) ->
                let t = f(Unit)
                in
                    state(i - 1)(if i % 2 == 0
                    then
                        Held(wrapOf(i))([t])
                    else Held(f)([t, t]))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let show (n: Int) =
    match []
    |> Held(given (u) -> "x")
    |> state(n) with
        | Held(f, xs) ->
            if churn(200)([]) == 200
            then f(Unit) + "," + Ashes.Text.join(",")(xs)
            else ""

let recursive once (i: Int) (b: Held) =
    match b with
        | Held(f, xs) ->
            if i == 0
            then f(Unit) + "," + Ashes.Text.join(",")(xs)
            else
                let t = f(Unit)
                in
                    [t]
                    |> Held(wrapOf(3))
                    |> once(i - 1)

Ashes.IO.print(show(150) + " " + show(3) + " " + once(1)(Held(given (u) -> "x")([])))
