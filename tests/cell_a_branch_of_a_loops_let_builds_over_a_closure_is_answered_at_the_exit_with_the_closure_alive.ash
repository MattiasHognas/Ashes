// expect: t2
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

type Bx =
    | Bx(Unit -> Str)
    | No

let show b =
    match b with
        | Bx(f) -> f(Unit)
        | No -> "no"

let recursive go i st (acc: Str) =
    if i == 0
    then Ok(st)
    else
        let f = mk(i)
        in
            let b =
                if i % 3 == 0
                then No
                else Bx(f)
            in
                if i == 2
                then Ok(b)
                else go(i - 1)(st)(acc)

Ashes.IO.print(match go(8)(No)("") with
    | Ok(b) -> show(b)
    | Error(_) -> "e")
