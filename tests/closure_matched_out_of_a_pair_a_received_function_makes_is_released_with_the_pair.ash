// expect: item3!item4!item5!item9!item3!;item2!item3!item5!item9!item2!;item1!item2!item5!item9!item1!;|item77!item77!item88!item88!|item77!
// A function received as a parameter makes a pair with a closure in it, and the closure matched out of it is
// returned: the pair is released with its own reference, and one of the program is left alone.
let text i = "item" + Ashes.Text.fromInt(i)

let made i =
    (let s = text(i)
    in
        given (u: Unit) -> s + "!")

let making n i st = (made(n), text(i))

let programs = (made(77), "q")

let choosing n i st =
    if n == 0
    then programs
    else (made(n), text(i))

let opened run =
    match run(4)((made(2), "")) with
        | (f, "x") -> made(8)
        | (f, _) -> f

let missed run =
    match run(4)((made(2), "")) with
        | (f, "x") -> f
        | _ -> made(9)

let own i st = st

let ownOf n run =
    match run(4)((made(n), "o")) with
        | (f, "o") -> f
        | _ -> made(9)

let round n =
    opened(making(n))(Unit) + opened(making(n + 1))(Unit) + ownOf(5)(own)(Unit) + missed(making(n))(Unit) + opened(choosing(n))(Unit) + ";"

let recursive rounds n acc =
    if n <= 0
    then acc
    else rounds(n - 1)(acc + round(n))

Ashes.IO.print(rounds(3)("") + "|" + opened(choosing(0))(Unit) + opened(choosing(0))(Unit) + ownOf(88)(own)(Unit) + ownOf(88)(own)(Unit) + "|" + (match programs with
    | (f, _) -> f(Unit)))
