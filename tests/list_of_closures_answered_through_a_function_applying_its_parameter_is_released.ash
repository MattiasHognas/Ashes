// expect: item3+item4,item6+item3+item4,item3+item4|item3+item4,item77+item78,item5;item2+item3,item5+item2+item3,item2+item3|item2+item3,item77+item78,item5;item1+item2,item4+item1+item2,item1+item2|item1+item2,item77+item78,item5;|item77+item78
// A function answers a list of closures as the function it received made it, and its own caller releases the
// list; the program's list and the list handed in are left alone.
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

let listed n i st = [made(n), made(n + i)]

let recursive grown n i st =
    if i <= 0
    then st
    else grown(n)(i - 1)(made(n + i - 1) :: st)

let programs = [made(77), made(78)]

let answering i st = programs

let own i st = st

let answered run =
    (let a = run(1)([])
    in a)

let direct run = run(2)([])

let handed xs run =
    (let a = run(1)(xs)
    in a)

let further run = answered(run)

let all run =
    run
    |> answered
    |> shown

let round n =
    all(listed(n)) + "," + shown(made(n + 3) :: answered(listed(n))) + "," + shown(n
    |> grown
    |> direct) + "|" + shown(n
    |> listed
    |> further) + "," + all(answering) + "," + shown(handed([made(5)])(own)) + ";"

let recursive rounds n acc =
    if n <= 0
    then acc
    else rounds(n - 1)(acc + round(n))

Ashes.IO.print(rounds(3)("") + "|" + shown(programs))
