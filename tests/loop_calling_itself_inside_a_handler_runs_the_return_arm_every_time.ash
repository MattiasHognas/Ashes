// expect: 2004 <<e4e2>>
capability Num =
    | next : Int -> Int

let recursive body : Int -> Int -> Int needs {Num} =
    given (i) ->
        given (acc) ->
            if i == 0
            then acc
            else
                if i % 2 == 0
                then body(i - 1)(acc)
                else
                    handle body(i - 1)(acc + i) with
                        | Num.next(s) -> resume(s + 1)
                        | return(v) -> v + 1000

let recursive arm i (acc: Str) =
    if i == 0
    then acc
    else
        if i % 2 == 0
        then arm(i - 1)(acc + "e")
        else
            handle perform Num.next(i) with
                | Num.next(s) ->
                    let r = resume(s + 1)
                    in "<" + r + ">"
                | return(v) -> arm(i - 1)(acc + Ashes.Text.fromInt(v))

let count =
    handle body(4)(0) with
        | Num.next(s) -> resume(s)

Ashes.IO.print(Ashes.Text.fromInt(count) + " " + arm(4)(""))
