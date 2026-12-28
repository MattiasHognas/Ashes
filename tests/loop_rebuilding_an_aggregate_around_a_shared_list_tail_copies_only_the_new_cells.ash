// A loop whose successor rebuilds an aggregate around the previous round's list tail conses new
// cells onto a shared tail: the back edge releases the references the arena successor's
// construction dup-transferred (the argument is handed on as a borrow of the cell's own word, not
// another holder), and the counted copy shares the counted suffix retained as its own tail instead
// of rebuilding every cell — linear per round, one live cell chain at 100,000 rounds.
// expect: done 100000
type Box(a) =
    | Empty
    | Full(a)

let recursive loop n acc =
    if n == 0
    then acc
    else
        let next =
            match acc with
                | Empty -> Empty
                | Full(xs) -> Full(1 :: xs)
        in loop(n - 1)(next)

match loop(100000)(Full([])) with
    | Full(xs) ->
        Ashes.IO.print("done " + Ashes.Text.fromInt(Ashes.Collection.List.length(xs)))
    | Empty -> Ashes.IO.print("e")
