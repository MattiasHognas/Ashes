// expect: passed
let recursive contains key values =
    match values with
        | [] -> false
        | head :: rest -> head == key || contains(key)(rest)

let makePartial n = contains(n)

let forward (n: Int) = makePartial(n)

let wrap (n: Int) =
    (let partial = makePartial(n)
    in
        given (xs) -> partial(xs))

let checkRound n = forward(n)([n, 0]) && wrap(n)([n])

let recursive rounds count =
    if count == 0
    then Ashes.IO.print("passed")
    else
        if checkRound(count)
        then rounds(count - 1)
        else Ashes.IO.panic("failed")

rounds(50)
