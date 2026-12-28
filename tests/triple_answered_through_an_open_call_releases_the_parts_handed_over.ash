// A function given as a parameter answers a triple it cannot build counted, a part being of a type it does not know: the parts it hands over are released.
// expect: item4!|item5!|item0!|word2
let text i = "item" + Ashes.Text.fromInt(i)

let made i =
    (let s = text(i)
    in
        given (u: Unit) -> s + "!")

let threefold n i st = (i, made(n), text(n + 1))

let programs = (7, made(5), "q")

let answering i st = programs

let matching i st = (i - 4, made(i + 5), "x")

let second run =
    match run(4)((0, made(2), "")) with
        | (n, f, "x") -> made(n)
        | (_, f, _) -> f

let texts n i st =
    (i, given (u: Unit) -> "word" + Ashes.Text.fromInt(n), text(n + 1))

Ashes.IO.print(second(threefold(4))(Unit) + "|" + second(answering)(Unit) + "|" + second(matching)(Unit) + "|" + second(texts(2))(Unit))
