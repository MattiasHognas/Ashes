// expect: 9864
capability Ord(a) =
    | compare : a -> a -> Int

let sub : Int -> Int -> Int =
    given (a) ->
        given (b) -> a - b

provide Ord(Int) =
    | compare = sub

let pick : a -> List(a) -> (Int, a) needs {Ord(a)} =
    given (x) ->
        given (items) ->
            match items with
                | [] -> (0, x)
                | y :: rest ->
                    (1, if Ord.compare(y)(x) < 0
                    then y
                    else x)

let label : a -> a -> Str needs {Ord(a)} =
    given (x) ->
        given (y) ->
            if Ord.compare(x)(y) < 0
            then "lt"
            else
                "ge-" + Ashes.Text.fromInt(Ord.compare(x)(y))

let recursive go : Int -> Int -> Int =
    given (i) ->
        given (acc) ->
            if i == 1000
            then acc
            else
                match pick(i)([3, i]) with
                    | (t, m) ->
                        go(i + 1)(acc + t + m + Ashes.Text.byteLength(label(i)(5)))

0
|> go(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
