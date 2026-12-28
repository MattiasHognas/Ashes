// expect: 0 7 14 3084 7
// A call takes a closure out of a fresh pair and the closure is applied at once
// (`first(pair(i))(Unit)`). The consumed pair gave up its cell alone, as if the result could hold
// its parts, but the result is the string the closure returned: the closure and what it captured
// stayed live on every call. A consumed tuple none of whose parts the result's type can contain is
// released with its parts.
let recursive callAll (acc: Int) (fs: List(Unit -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest ->
            callAll(acc + Ashes.Text.byteLength(f(Unit)))(rest)

let recursive paired (i: Int) (fs: List(Unit -> Str)) =
    if i <= 0
    then
        (given (u: Unit) ->
            "p" + Ashes.Text.fromInt(callAll(0)(fs)), i)
    else
        paired(i - 1)((given (u: Unit) -> Ashes.Text.fromInt(i) + "p") :: fs)

let captured (n: Int) =
    (let s = Ashes.Text.fromInt(n) + "s"
    in
        (given (u: Unit) -> s + "p", n))

let kept (n: Int) =
    (let s = Ashes.Text.fromInt(n) + "s"
    in
        (n, given (u: Unit) -> s, [s]))

let first p =
    match p with
        | (f, _) -> f

let middle p =
    match p with
        | (_, f, _) -> f

let recursive spare (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        spare(i - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(i)))

let recursive rounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let a =
            first(paired(i % 3)([]))(Unit)
        in
            let b =
                first(captured(i))(Unit)
            in
                let c =
                    middle(kept(i))(Unit)
                in
                    let later = spare(1000)(0)
                    in rounds(i - 1)(acc + Ashes.Text.byteLength(a) + Ashes.Text.byteLength(b) + Ashes.Text.byteLength(c) + later - later)

let long =
    Unit
    |> first(paired(50000)([]))
    |> Ashes.Text.byteLength

Ashes.IO.print(Ashes.Text.fromInt(rounds(0)(0)) + " " + Ashes.Text.fromInt(rounds(1)(0)) + " " + Ashes.Text.fromInt(rounds(2)(0)) + " " + Ashes.Text.fromInt(rounds(300)(0)) + " " + Ashes.Text.fromInt(long))
