// expect: item1+item3,item5,item1+item2,item77,item77;item1+item2,item5,item1,item77,item77;item1,item5,item0,item77,item77;|item77
// One branch of an `if` or a match answers what a call made, a variant over a list of closures, and the other
// builds one or answers the program's: the call's value is released, the program's is left alone.
type Box =
    | Box(List(Unit -> Str))
    | Hollow

let text i = "item" + Ashes.Text.fromInt(i)

let made i =
    (let s = text(i)
    in
        given (u: Unit) -> s)

let recursive shown fs =
    match fs with
        | [] -> ""
        | f :: [] -> f(Unit)
        | f :: rest -> f(Unit) + "+" + shown(rest)

let show v =
    match v with
        | Box(fs) -> shown(fs)
        | Hollow -> "h"

let boxed n i st =
    if n <= 1
    then Box([made(n)])
    else Box([made(i), made(n)])

let programs = Box([made(77)])

let answering i st = programs

let put run k =
    (let a = run(1)(Hollow)
    in
        if k == 0
        then Box([made(5)])
        else a)

let either c run other =
    (let a =
        if c
        then run(1)(Hollow)
        else other(1)(Hollow)
    in show(a))

let matched run k =
    (let a = run(1)(Hollow)
    in
        match k with
            | 0 -> programs
            | _ -> a)

let round n =
    show(put(boxed(n))(1)) + "," + show(put(boxed(n))(0)) + "," + either(true)(boxed(n - 1))(answering) + "," + either(false)(boxed(n))(answering) + "," + show(matched(boxed(n))(0)) + ";"

let recursive rounds n acc =
    if n <= 0
    then acc
    else rounds(n - 1)(acc + round(n))

Ashes.IO.print(rounds(3)("") + "|" + show(programs))
