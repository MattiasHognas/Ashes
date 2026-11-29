// expect: ok
import Ashes.Test.assertEqual
let check : a -> a -> a -> Unit needs {ConsoleIO} requires {Eq(a)} =
    given (expected) ->
        given (operatorValue) ->
            given (methodValue) ->
                let checkedOperator = assertEqual(expected)(operatorValue)
                in assertEqual(expected)(methodValue)

let intEq =
    7
    |> Eq.equal(7)
    |> check(true)(7 == 7)

let intLess =
    3
    |> Ord.less(2)
    |> check(true)(2 < 3)

Ashes.IO.print("ok")
