// expect: t3>=t2 t3:t3 [t4] true false 5.5 1266
// A lambda of two stages applied where it is written, whose body asks for a trait at a type only its arguments fix: at the top level, in a loop, under a let, in a constrained function used at two types.
let tx i = "t" + Ashes.Text.fromInt(i)

let ordered =
    2
    |> tx
    |> ((given (left) ->
        given (right) ->
            if left >= right
            then left + ">=" + right
            else right))(tx(3))

let shown =
    3
    |> tx
    |> ((given (left) ->
        given (right) ->
            if left == right
            then left + ":" + right
            else right))(tx(3))

let underLet =
    1
    |> tx
    |> ((let s = tx(4)
    in
        given (l) ->
            given (r) ->
                if l == r
                then "[" + s + "]"
                else s))(tx(1))

let same a b =
    ((given (x) ->
        given (y) -> x == y))(a)(b)

let sum =
    ((given (x) ->
        given (y) -> x + y))(2.5)(3.0)

let recursive rounds i acc =
    if i == 200
    then acc
    else
        let s = tx(i)
        in
            let picked =
                i % 5
                |> tx
                |> ((given (u) ->
                    given (v) ->
                        if u <= v
                        then u + s + v
                        else v + s))(tx(i % 7))
            in
                rounds(i + 1)(acc + Ashes.Text.byteLength(picked) + (if same(s)(picked)
                then 1
                else 0))

let truth b =
    if b
    then "true"
    else "false"

[ordered, shown, underLet, 1
|> tx
|> same(tx(1))
|> truth, 2
|> same(1)
|> truth, Ashes.Text.fromFloat(sum), 0
|> rounds(0)
|> Ashes.Text.fromInt]
|> Ashes.Text.join(" ")
|> Ashes.IO.print
