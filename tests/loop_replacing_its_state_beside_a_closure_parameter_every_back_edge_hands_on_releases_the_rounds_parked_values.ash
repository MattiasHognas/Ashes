// expect: 5
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let sf f = f(Unit)

let mk i =
    if i % 4 == 3
    then []
    else [cl(tx(i)), cl(tx(i + 9))]

let show v = Ashes.Text.join(";")(Ashes.Collection.List.map(sf)(v))

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100), mk(i + 200)]

let part (x: List(Unit -> Str)) =
    match x with
        | f :: _ ->
            [given (u: Unit) -> f(Unit) + "."]
        | [] -> []

let recursive loop i n (k: Unit -> Str) st =
    if i == n
    then [st, [k]]
    else
        match mks(i) with
            | _ :: x :: _ -> loop(i + 1)(n)(k)(part(x))
            | _ -> loop(i + 1)(n)(k)([k])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Text.byteLength(Ashes.Text.join("#")(Ashes.Collection.List.map(show)(loop(0)(2000)(cl(tx(5)))(mk(900)))))))
