class UnprocessableFieldError(Exception):
    """this field can never be processed, so retrying is pointless"""
